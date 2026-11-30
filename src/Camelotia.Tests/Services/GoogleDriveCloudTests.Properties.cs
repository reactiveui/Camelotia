// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Web;
using Akavache;
using Akavache.SystemTextJson;
using Camelotia.Services.Configuration;
using Camelotia.Services.Models;
using Camelotia.Services.Providers;
using Camelotia.Tests.Fakes;
using Camelotia.Tests.Infrastructure;
using CsCheck;
using Google.Apis.Http;
using Google.Apis.Util.Store;
using ReactiveUI.Primitives;

namespace Camelotia.Tests.Services;

/// <summary>Property tests for <see cref="GoogleDriveCloud"/>.</summary>
public sealed partial class GoogleDriveCloudTests
{
    /// <summary>The cache key prefix every Google Drive credential uses.</summary>
    private const string KeyPrefix = "google-drive-";

    /// <summary>The Drive files list path.</summary>
    private const string FilesPath = "/drive/v3/files";

    /// <summary>The most operations one generated sequence holds.</summary>
    private const int MaxOperations = 12;

    /// <summary>The most files one generated listing holds.</summary>
    private const int MaxFiles = 8;

    /// <summary>The most files one generated page holds.</summary>
    private const int MaxPageSize = 4;

    /// <summary>The most cache keys one generated test adds.</summary>
    private const int MaxKeys = 6;

    /// <summary>The step that stores a value.</summary>
    private const int Store = 0;

    /// <summary>The step that reads a value.</summary>
    private const int Read = 1;

    /// <summary>The step that deletes a value.</summary>
    private const int Remove = 2;

    /// <summary>The credential keys the store sees, which are few so the steps collide.</summary>
    private static readonly Gen<string> StoreKeys = Gen.OneOf("a", "b", "user", "k/1", "k 2");

    /// <summary>Generates the steps a store sees: the kind, the key and the value.</summary>
    private static readonly Gen<(int Kind, string Key, string Value)> StoreSteps = Gen.Select(Gen.Int[Store, Remove], StoreKeys, OAuthRedirectGenerators.Values);

    /// <summary>Generates key text that follows a provider prefix, or stands alone as an unrelated key.</summary>
    private static readonly Gen<string> KeyTails = Gen.OneOf("x", "user", "a-b", "token", string.Empty, "1");

    /// <summary>Runs any sequence of store, read and delete steps against a dictionary model.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task DataStore_FollowsADictionaryModel() =>
        await Assert.That(static () => StoreSteps.List[0, MaxOperations].SampleAsync(async static steps =>
        {
            using var cache = new InMemoryBlobCache(new SystemJsonSerializer());
            IDataStore? store = null;
            using var cloud = new GoogleDriveCloud(
                new CloudParameters(),
                cache,
                new(),
                (_, _, dataStore, _) =>
                {
                    store = dataStore;
                    return Task.FromResult<IConfigurableHttpClientInitializer>(new FakeGoogleCredential());
                },
                new StubGoogleHttpClientFactory(new()));
            await cloud.OAuth(CancellationToken.None);
            Dictionary<string, string> model = [];

            foreach (var (kind, key, value) in steps)
            {
                if (kind == Store)
                {
                    await store!.StoreAsync(key, value);
                    model[key] = value;
                }
                else if (kind == Read)
                {
                    _ = model.TryGetValue(key, out var expected);
                    await Assert.That(await store!.GetAsync<string>(key)).IsEqualTo(expected);
                }
                else
                {
                    await store!.DeleteAsync<string>(key);
                    _ = model.Remove(key);
                }
            }

            var keys = await cache.GetAllKeys().ToList().ToTask();
            await Assert.That(keys.Count).IsEqualTo(model.Count);
            foreach (var key in model.Keys)
            {
                await Assert.That(keys).Contains($"{KeyPrefix}{cloud.Id}-{key}");
            }
        })).ThrowsNothing();

    /// <summary>Removes only the keys the signing-out provider owns, leaving other providers and unrelated keys.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Logout_RemovesOnlyTheProvidersOwnKeys() =>
        await Assert.That(static () => Gen.Select(KeyTails.List[0, MaxKeys], KeyTails.List[0, MaxKeys], KeyTails.List[0, MaxKeys]).SampleAsync(async static input =>
        {
            var (ownTails, otherTails, unrelatedTails) = input;
            using var cache = new InMemoryBlobCache(new SystemJsonSerializer());
            using var first = CreateIdle(cache);
            using var second = CreateIdle(cache);
            HashSet<string> kept = [];
            HashSet<string> removed = [];
            foreach (var tail in ownTails)
            {
                _ = removed.Add($"{KeyPrefix}{first.Id}-{tail}");
            }

            foreach (var tail in otherTails)
            {
                _ = kept.Add($"{KeyPrefix}{second.Id}-{tail}");
            }

            foreach (var tail in unrelatedTails)
            {
                _ = kept.Add($"other-{tail}");
                _ = kept.Add($"{KeyPrefix}{tail}");
                _ = kept.Add($"{KeyPrefix}{first.Id}{tail}");
            }

            foreach (var key in removed)
            {
                _ = await cache.InsertObject(key, key).ToTask();
            }

            foreach (var key in kept)
            {
                _ = await cache.InsertObject(key, key).ToTask();
            }

            await first.Logout(CancellationToken.None);

            var remaining = await cache.GetAllKeys().ToList().ToTask();
            await Assert.That(remaining).IsEquivalentTo(kept);
        })).ThrowsNothing();

    /// <summary>Signs back in from any saved key the provider owns.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Constructor_RestoresWhenAnOwnedKeyExists() =>
        await Assert.That(static () => KeyTails.SampleAsync(async static tail =>
        {
            using var cache = new InMemoryBlobCache(new SystemJsonSerializer());
            var parameters = new CloudParameters();
            _ = await cache.InsertObject($"{KeyPrefix}{parameters.Id}-{tail}", tail).ToTask();

            using var cloud = Create(cache, new(), new(), parameters);
            var authorized = await cloud.IsAuthorized.Where(static value => value).Timeout(RestoreTimeout).FirstAsync();

            await Assert.That(authorized).IsTrue();
        })).ThrowsNothing();

    /// <summary>Stays signed out and never asks to sign in when no saved key belongs to the provider.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Constructor_StaysSignedOutWithoutAnOwnedKey() =>
        await Assert.That(static () => Gen.Select(KeyTails.List[0, MaxKeys], Gen.Guid).SampleAsync(async static input =>
        {
            var (tails, otherId) = input;
            using var cache = new InMemoryBlobCache(new SystemJsonSerializer());
            foreach (var tail in tails)
            {
                _ = await cache.InsertObject($"{KeyPrefix}{otherId}-{tail}", tail).ToTask();
            }

            var asked = 0;
            using var cloud = new GoogleDriveCloud(
                new CloudParameters(),
                cache,
                new(),
                (_, _, _, _) =>
                {
                    asked++;
                    return Task.FromResult<IConfigurableHttpClientInitializer>(new FakeGoogleCredential());
                },
                null);
            await Task.Yield();

            await Assert.That(await cloud.IsAuthorized.FirstAsync()).IsFalse();
            await Assert.That(asked).IsZero();
        })).ThrowsNothing();

    /// <summary>Reads every file once and in order across any page split, with a missing size as 0 and the id as the path.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task GetFiles_ReadsEveryFileAcrossPages() =>
        await Assert.That(static () => Gen.Select(Gen.Select(Gen.Bool, Gen.Long).List[0, MaxFiles], Gen.Int[1, MaxPageSize])
            .SampleAsync(async static input =>
        {
            var (sizes, pageSize) = input;
            var handler = new StubHttpHandler().On(HttpMethod.Get, FilesPath, request => StubHttpHandler.Json(Page(sizes, pageSize, request)));
            using var cache = new InMemoryBlobCache(new SystemJsonSerializer());
            using var cloud = Create(cache, handler, new());
            await cloud.OAuth(CancellationToken.None);

            List<FileModel> files = [.. await cloud.GetFiles("/", CancellationToken.None)];

            await Assert.That(files.Count).IsEqualTo(sizes.Count);
            for (var i = 0; i < files.Count; i++)
            {
                await Assert.That(files[i].Path).IsEqualTo($"id{i}");
                await Assert.That(files[i].Name).IsEqualTo($"name{i}");
                await Assert.That(files[i].Size).IsEqualTo(sizes[i].Item1 ? sizes[i].Item2 : 0);
                await Assert.That(files[i].IsFolder).IsFalse();
            }

            await Assert.That(handler.Requests.Count).IsEqualTo(Math.Max(1, (sizes.Count + pageSize - 1) / pageSize));
        })).ThrowsNothing();

    /// <summary>Refuses every Drive call before sign-in and after sign-out.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task DriveCalls_RequireASignIn() =>
        await Assert.That(static () => Gen.Bool.SampleAsync(async static signedInFirst =>
        {
            using var cache = new InMemoryBlobCache(new SystemJsonSerializer());
            using var cloud = CreateIdle(cache);
            if (signedInFirst)
            {
                await cloud.OAuth(CancellationToken.None);
                await cloud.Logout(CancellationToken.None);
            }

            _ = await Assert.That(async () => await cloud.GetFiles("/", CancellationToken.None)).ThrowsExactly<InvalidOperationException>();
            _ = await Assert.That(async () => await cloud.DownloadFile("1", Stream.Null, CancellationToken.None)).ThrowsExactly<InvalidOperationException>();
            _ = await Assert.That(async () => await cloud.UploadFile("/", Stream.Null, "a", CancellationToken.None)).ThrowsExactly<InvalidOperationException>();
            _ = await Assert.That(async () => await cloud.RenameFile("1", "b", CancellationToken.None)).ThrowsExactly<InvalidOperationException>();
            _ = await Assert.That(async () => await cloud.Delete("1", isFolder: false, CancellationToken.None)).ThrowsExactly<InvalidOperationException>();
            await Assert.That(await cloud.IsAuthorized.FirstAsync()).IsFalse();
        })).ThrowsNothing();

    /// <summary>Creates a provider whose sign-in succeeds with a fake credential and whose requests go to the stub.</summary>
    /// <param name="cache">The credential cache.</param>
    /// <returns>The provider.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static GoogleDriveCloud CreateIdle(IBlobCache cache) => Create(cache, new(), new());

    /// <summary>Creates a provider with the given parameters whose sign-in returns the credential.</summary>
    /// <param name="cache">The credential cache.</param>
    /// <param name="handler">The stub.</param>
    /// <param name="credential">The credential the sign-in returns.</param>
    /// <param name="parameters">The saved parameters.</param>
    /// <returns>The provider.</returns>
    private static GoogleDriveCloud Create(IBlobCache cache, StubHttpHandler handler, FakeGoogleCredential credential, CloudParameters parameters) =>
        new(parameters, cache, new GoogleDriveCloudOptions(), (_, _, _, _) => Task.FromResult<IConfigurableHttpClientInitializer>(credential), new StubGoogleHttpClientFactory(handler));

    /// <summary>Builds the reply for the page the request asks for.</summary>
    /// <param name="sizes">The size of each file, or <see langword="null"/> when the reply omits it.</param>
    /// <param name="pageSize">The number of files per page.</param>
    /// <param name="request">The request, which carries the page token.</param>
    /// <returns>The reply JSON.</returns>
    private static string Page(List<(bool HasSize, long Size)> sizes, int pageSize, HttpRequestMessage request)
    {
        var token = HttpUtility.ParseQueryString(request.RequestUri!.Query)["pageToken"];
        var start = token is null ? 0 : int.Parse(token, CultureInfo.InvariantCulture);
        var end = Math.Min(sizes.Count, start + pageSize);
        List<string> files = [];
        for (var i = start; i < end; i++)
        {
            var size = sizes[i].HasSize ? $",\"size\":\"{sizes[i].Size.ToString(CultureInfo.InvariantCulture)}\"" : string.Empty;
            files.Add($$"""{"id":"id{{i}}","name":"name{{i}}"{{size}}}""");
        }

        var next = end < sizes.Count ? $"\"nextPageToken\":\"{end}\"," : string.Empty;
        return $$"""{{{next}}"files":[{{string.Join(',', files)}}]}""";
    }
}
