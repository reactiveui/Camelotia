// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Runtime.CompilerServices;
using Camelotia.Services.Models;
using Camelotia.Services.Providers;
using Camelotia.Tests.Infrastructure;
using CsCheck;
using FluentFTP;
using ReactiveUI.Primitives;

namespace Camelotia.Tests.Services;

/// <summary>Property tests for <see cref="FtpCloud"/>.</summary>
public sealed partial class FtpCloudTests
{
    /// <summary>The root path.</summary>
    private const string Root = "/";

    /// <summary>The longest sequence of sign-ins and sign-outs the model test runs.</summary>
    private const int MaxOperations = 10;

    /// <summary>The most entries one generated listing holds.</summary>
    private const int MaxEntries = 6;

    /// <summary>The step that signs in to a server that accepts the connection.</summary>
    private const int GoodSignIn = 0;

    /// <summary>The step that signs in to a server that refuses the connection.</summary>
    private const int FailedSignIn = 1;

    /// <summary>The step that signs out.</summary>
    private const int SignOut = 2;

    /// <summary>The kinds of step the sign-in model test takes.</summary>
    private static readonly Gen<int> Steps = Gen.Int[GoodSignIn, SignOut];

    /// <summary>Generates modification times, with the value FTP servers use for unknown.</summary>
    private static readonly Gen<DateTime> Times = Gen.OneOf(Gen.Const(DateTime.MinValue), Gen.DateTime);

    /// <summary>Builds a trail with one entry per segment plus the root, each holding the folders the server listed.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task GetBreadCrumbs_BuildsTheTrailFromAnyMixedPath() =>
        await Assert.That(static () => PathGenerators.MixedPaths.SampleAsync(async static input =>
        {
            var (segments, path) = input;
            List<string> listed = [];
            using var cloud = await SignIn(ListingClient(listed));
            listed.Clear();

            List<FolderModel> trail = [.. await cloud.GetBreadCrumbs(path, CancellationToken.None)];

            await Assert.That(trail.Count).IsEqualTo(segments.Count + 1);
            await Assert.That(trail[0].FullPath).IsEqualTo(Root);
            await Assert.That(trail[0].Name).IsEqualTo(Root);
            for (var i = 0; i < segments.Count; i++)
            {
                await Assert.That(trail[i + 1].FullPath).IsEqualTo($"{trail[i].FullPath.TrimEnd('/')}/{segments[i]}");
                await Assert.That(trail[i + 1].Name).IsEqualTo(segments[i]);
            }

            await Assert.That(listed).IsEquivalentTo(trail.ConvertAll(static folder => folder.FullPath));
            foreach (var folder in trail)
            {
                List<FolderModel> children = [.. folder.Children];
                var parent = folder.FullPath.TrimEnd('/');
                await Assert.That(children.ConvertAll(static child => child.FullPath)).IsEquivalentTo([$"{parent}/d1", $"{parent}/d2"]);
                await Assert.That(children.ConvertAll(static child => child.Name)).IsEquivalentTo(["d1", "d2"]);
            }
        })).ThrowsNothing();

    /// <summary>Sends folder, upload and rename targets that follow the path model.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Operations_SendTheModelTargets() =>
        await Assert.That(static () => Gen.Select(PathGenerators.SlashPaths, PathGenerators.EntryNames).SampleAsync(async static input =>
        {
            var ((_, folder), name) = input;
            var client = ListingClient([])
                .On(nameof(IAsyncFtpClient.CreateDirectory), static _ => Task.FromResult(true))
                .On(nameof(IAsyncFtpClient.UploadStream), static _ => Task.FromResult(FtpStatus.Success));
            using var cloud = await SignIn(client);

            await cloud.CreateFolder(folder, name, CancellationToken.None);
            await cloud.UploadFile(folder, Stream.Null, name, CancellationToken.None);
            await cloud.RenameFile(folder, name, CancellationToken.None);

            var combined = $"{folder.TrimEnd('/')}/{name}";
            var trimmed = folder.TrimEnd('/');
            var split = trimmed.LastIndexOf('/');
            var parent = split <= 0 ? Root : trimmed[..split];
            await Assert.That(ArgumentsOf(client, nameof(IAsyncFtpClient.CreateDirectory))[0]).IsEqualTo(combined);
            await Assert.That(ArgumentsOf(client, nameof(IAsyncFtpClient.UploadStream))[1]).IsEqualTo(combined);
            await Assert.That(ArgumentsOf(client, nameof(IAsyncFtpClient.Rename))[0]).IsEqualTo(folder);
            await Assert.That(ArgumentsOf(client, nameof(IAsyncFtpClient.Rename))[1]).IsEqualTo($"{parent.TrimEnd('/')}/{name}");
        })).ThrowsNothing();

    /// <summary>Maps every listed entry in order, with unknown times as null and any other time as the same UTC instant.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task GetFiles_MapsEveryEntryAndTime() =>
        await Assert.That(static () => Gen.Select(PathGenerators.EntryNames, Gen.Bool, Gen.Long, Times).List[0, MaxEntries].SampleAsync(async static entries =>
        {
            FtpListItem[] listing = [.. entries.ConvertAll(static entry => ToItem(entry.Item1, entry.Item2, entry.Item3, entry.Item4))];
            var client = new InterfaceFake<IAsyncFtpClient>().On(nameof(IAsyncFtpClient.GetListing), _ => Task.FromResult(listing));
            using var cloud = await SignIn(client);

            List<FileModel> files = [.. await cloud.GetFiles(Root, CancellationToken.None)];

            await Assert.That(files.Count).IsEqualTo(entries.Count);
            for (var i = 0; i < files.Count; i++)
            {
                await Assert.That(files[i].Name).IsEqualTo(entries[i].Item1);
                await Assert.That(files[i].Path).IsEqualTo($"/{entries[i].Item1}");
                await Assert.That(files[i].IsFolder).IsEqualTo(entries[i].Item2);
                await Assert.That(files[i].Size).IsEqualTo(entries[i].Item3);
                if (entries[i].Item4 == DateTime.MinValue)
                {
                    await Assert.That(files[i].Modified).IsNull();
                }
                else
                {
                    await Assert.That(files[i].Modified!.Value.Offset).IsEqualTo(TimeSpan.Zero);
                    await Assert.That(files[i].Modified!.Value.UtcTicks).IsEqualTo(entries[i].Item4.Ticks);
                }
            }
        })).ThrowsNothing();

    /// <summary>Follows a signed-in model across any run of good sign-ins, failed sign-ins and sign-outs, and disposes every client once.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task HostAuthAndLogout_FollowASignedInModel() =>
        await Assert.That(static () => Steps.List[0, MaxOperations].SampleAsync(async static operations =>
        {
            List<InterfaceFake<IAsyncFtpClient>> clients = [];
            var failing = false;
            using var cloud = new FtpCloud(new CloudParameters(), (_, _, _, _) =>
            {
                var client = new InterfaceFake<IAsyncFtpClient>().On(nameof(IAsyncFtpClient.GetListing), static _ => Task.FromResult<FtpListItem[]>([]));
                _ = failing ? client.On(nameof(IAsyncFtpClient.Connect), static _ => Task.FromException(new IOException("refused"))) : client;
                clients.Add(client);
                return client.Instance;
            });
            var signedIn = false;

            foreach (var step in operations)
            {
                failing = step == FailedSignIn;
                if (step == SignOut)
                {
                    await cloud.Logout(CancellationToken.None);
                    signedIn = false;
                }
                else if (failing)
                {
                    _ = await Assert.That(async () => await cloud.HostAuth(Host, Port, User, TestValues.Password, CancellationToken.None)).ThrowsExactly<IOException>();
                }
                else
                {
                    await cloud.HostAuth(Host, Port, User, TestValues.Password, CancellationToken.None);
                    signedIn = true;
                }

                failing = false;
                await Assert.That(await cloud.IsAuthorized.FirstAsync()).IsEqualTo(signedIn);
                if (signedIn)
                {
                    _ = await cloud.GetFiles(Root, CancellationToken.None);
                }
                else
                {
                    _ = await Assert.That(async () => await cloud.GetFiles(Root, CancellationToken.None)).ThrowsExactly<InvalidOperationException>();
                }
            }

            foreach (var client in clients)
            {
                await Assert.That(CountOf(client, nameof(IAsyncDisposable.DisposeAsync))).IsEqualTo(1);
            }
        })).ThrowsNothing();

    /// <summary>Creates a fake client that lists two folders and a file for any path, and records the paths it listed.</summary>
    /// <param name="listed">Receives each path the client was asked to list.</param>
    /// <returns>The fake client.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static InterfaceFake<IAsyncFtpClient> ListingClient(List<string> listed) =>
        new InterfaceFake<IAsyncFtpClient>().On(nameof(IAsyncFtpClient.GetListing), args =>
        {
            var path = (string)args[0]!;
            listed.Add(path);
            var folder = path.TrimEnd('/');
            return Task.FromResult<FtpListItem[]>(
            [
                new("d1", 0, FtpObjectType.Directory, DateTime.MinValue) { FullName = $"{folder}/d1" },
                new("f", 1, FtpObjectType.File, DateTime.MinValue) { FullName = $"{folder}/f" },
                new("d2", 0, FtpObjectType.Directory, DateTime.MinValue) { FullName = $"{folder}/d2" },
            ]);
        });

    /// <summary>Creates a listed entry whose full name is the name under the root.</summary>
    /// <param name="name">The entry name.</param>
    /// <param name="isFolder">Whether the entry is a folder.</param>
    /// <param name="size">The size in bytes.</param>
    /// <param name="modified">The modification time.</param>
    /// <returns>The entry.</returns>
    private static FtpListItem ToItem(string name, bool isFolder, long size, DateTime modified) =>
        new(name, size, isFolder ? FtpObjectType.Directory : FtpObjectType.File, modified) { FullName = $"/{name}" };

    /// <summary>Counts the calls a fake received for a method.</summary>
    /// <param name="client">The fake client.</param>
    /// <param name="method">The method name.</param>
    /// <returns>The number of calls.</returns>
    private static int CountOf(InterfaceFake<IAsyncFtpClient> client, string method)
    {
        var count = 0;
        foreach (var call in client.Calls)
        {
            count += call == method ? 1 : 0;
        }

        return count;
    }
}
