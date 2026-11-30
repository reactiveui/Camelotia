// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Runtime.CompilerServices;
using Camelotia.Services.Models;
using Camelotia.Services.Providers;
using Camelotia.Tests.Infrastructure;
using CsCheck;
using ReactiveUI.Primitives;
using Renci.SshNet;

namespace Camelotia.Tests.Services;

/// <summary>Property tests for <see cref="SftpCloud"/>.</summary>
public sealed partial class SftpCloudTests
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

    /// <summary>Generates entry names, including the dot entries servers list.</summary>
    private static readonly Gen<string> ListedNames = Gen.OneOf(".", "..", "a", "b", "docs", ".hidden", "...");

    /// <summary>Builds a trail with one entry per segment plus the root, each holding the folders the server listed.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task GetBreadCrumbs_BuildsTheTrailFromAnyMixedPath() =>
        await Assert.That(static () => PathGenerators.MixedPaths.SampleAsync(async static input =>
        {
            var (segments, path) = input;
            using var cloud = await SignIn(DotListingClient());

            List<FolderModel> trail = [.. await cloud.GetBreadCrumbs(path, CancellationToken.None)];

            await Assert.That(trail.Count).IsEqualTo(segments.Count + 1);
            await Assert.That(trail[0].FullPath).IsEqualTo(Root);
            await Assert.That(trail[0].Name).IsEqualTo(Root);
            for (var i = 0; i < segments.Count; i++)
            {
                await Assert.That(trail[i + 1].FullPath).IsEqualTo($"{trail[i].FullPath.TrimEnd('/')}/{segments[i]}");
                await Assert.That(trail[i + 1].Name).IsEqualTo(segments[i]);
            }

            foreach (var folder in trail)
            {
                List<FolderModel> children = [.. folder.Children];
                var parent = folder.FullPath.TrimEnd('/');
                await Assert.That(children.ConvertAll(static child => child.FullPath)).IsEquivalentTo([$"{parent}/d1", $"{parent}/d2"]);
                await Assert.That(children.ConvertAll(static child => child.Name)).IsEquivalentTo(["d1", "d2"]);
            }
        })).ThrowsNothing();

    /// <summary>Sends folder, upload, rename and delete targets that follow the path model, turning backslashes into slashes.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Operations_SendTheModelTargets() =>
        await Assert.That(static () => Gen.Select(PathGenerators.MixedPaths, PathGenerators.EntryNames).SampleAsync(async static input =>
        {
            var ((_, folder), name) = input;
            var client = DotListingClient();
            using var cloud = await SignIn(client);

            await cloud.CreateFolder(folder, name, CancellationToken.None);
            await cloud.UploadFile(folder, Stream.Null, name, CancellationToken.None);
            await cloud.RenameFile(folder, name, CancellationToken.None);
            await cloud.Delete(folder, isFolder: true, CancellationToken.None);

            var normalized = folder.Replace('\\', '/');
            var combined = $"{normalized.TrimEnd('/')}/{name}";
            var trimmed = normalized.TrimEnd('/');
            var split = trimmed.LastIndexOf('/');
            var parent = split <= 0 ? Root : trimmed[..split];
            await Assert.That(client.Arguments[client.Calls.IndexOf(nameof(ISftpClient.CreateDirectoryAsync))][0]).IsEqualTo(combined);
            await Assert.That(client.Arguments[client.Calls.IndexOf(nameof(ISftpClient.UploadFileAsync))][1]).IsEqualTo(combined);
            var rename = client.Arguments[client.Calls.IndexOf(nameof(ISftpClient.RenameFileAsync))];
            await Assert.That(rename[0]).IsEqualTo(normalized);
            await Assert.That(rename[1]).IsEqualTo($"{parent.TrimEnd('/')}/{name}");
            await Assert.That(client.Arguments[client.Calls.IndexOf(nameof(ISftpClient.DeleteDirectoryAsync))][0]).IsEqualTo(normalized);
        })).ThrowsNothing();

    /// <summary>Drops the dot entries from a listing and keeps every other entry in order.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task GetFiles_NeverReturnsTheDotEntries() =>
        await Assert.That(static () => Gen.Select(ListedNames, Gen.Bool).List[0, MaxEntries].SampleAsync(async static entries =>
        {
            var client = new InterfaceFake<ISftpClient>().On(nameof(ISftpClient.ListDirectoryAsync), _ =>
                Entries([.. entries.ConvertAll(static entry => Entry(entry.Item1, $"/{entry.Item1}", entry.Item2))]));
            using var cloud = await SignIn(client);

            List<FileModel> files = [.. await cloud.GetFiles(Root, CancellationToken.None)];

            List<(string, bool)> expected = [];
            foreach (var (name, isFolder) in entries)
            {
                if (name is not ("." or ".."))
                {
                    expected.Add((name, isFolder));
                }
            }

            await Assert.That(files.ConvertAll(static file => (file.Name, file.IsFolder))).IsEquivalentTo(expected);
            await Assert.That(files.ConvertAll(static file => file.Path)).IsEquivalentTo(expected.ConvertAll(static entry => $"/{entry.Item1}"));
        })).ThrowsNothing();

    /// <summary>Follows a signed-in model across any run of good sign-ins, failed sign-ins and sign-outs, and disposes every client once.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task HostAuthAndLogout_FollowASignedInModel() =>
        await Assert.That(static () => Steps.List[0, MaxOperations].SampleAsync(async static operations =>
        {
            List<InterfaceFake<ISftpClient>> clients = [];
            var failing = false;
            using var cloud = new SftpCloud(new CloudParameters(), (_, _, _, _) =>
            {
                var client = new InterfaceFake<ISftpClient>().On(nameof(ISftpClient.ListDirectoryAsync), static _ => Entries());
                _ = failing ? client.On(nameof(ISftpClient.ConnectAsync), static _ => Task.FromException(new IOException("refused"))) : client;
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
                await Assert.That(CountOf(client, nameof(IDisposable.Dispose))).IsEqualTo(1);
            }
        })).ThrowsNothing();

    /// <summary>Creates a fake client that lists the dot entries, two folders and a file for any path.</summary>
    /// <returns>The fake client.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static InterfaceFake<ISftpClient> DotListingClient() =>
        new InterfaceFake<ISftpClient>().On(nameof(ISftpClient.ListDirectoryAsync), static args =>
        {
            var folder = ((string)args[0]!).TrimEnd('/');
            return Entries(
                Entry(".", $"{folder}/.", true),
                Entry("d1", $"{folder}/d1", true),
                Entry("f", $"{folder}/f", false),
                Entry("..", $"{folder}/..", true),
                Entry("d2", $"{folder}/d2", true));
        });

    /// <summary>Counts the calls a fake received for a method.</summary>
    /// <param name="client">The fake client.</param>
    /// <param name="method">The method name.</param>
    /// <returns>The number of calls.</returns>
    private static int CountOf(InterfaceFake<ISftpClient> client, string method)
    {
        var count = 0;
        foreach (var call in client.Calls)
        {
            count += call == method ? 1 : 0;
        }

        return count;
    }
}
