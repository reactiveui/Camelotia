// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Web;
using Camelotia.Services.Apis.Yandex;
using Camelotia.Services.Models;
using Camelotia.Services.Providers;
using Camelotia.Tests.Fakes;
using Camelotia.Tests.Infrastructure;
using CsCheck;
using ReactiveUI.Primitives;

namespace Camelotia.Tests.Services;

/// <summary>Property tests for <see cref="YandexDiskCloud"/>.</summary>
public sealed partial class YandexDiskCloudTests
{
    /// <summary>The message the sign-in throws when the redirect state is wrong.</summary>
    private const string StateMismatch = "The sign-in reply did not match this request.";

    /// <summary>The message the sign-in throws when there is no code and no explanation.</summary>
    private const string NoCode = "Yandex did not return a sign-in code.";

    /// <summary>The Yandex code exchange path.</summary>
    private const string TokenPath = "/token";

    /// <summary>The client identifier key.</summary>
    private const string ClientIdKey = "client_id";

    /// <summary>The longest sequence of sign-ins and sign-outs the model test runs.</summary>
    private const int MaxOperations = 10;

    /// <summary>The most items one generated folder holds.</summary>
    private const int MaxItems = 25;

    /// <summary>The largest total a generated reply claims.</summary>
    private const int MaxTotal = 50;

    /// <summary>The requests beyond one per full page that a listing may make: the last partial page and an empty one.</summary>
    private const int SpareRequests = 2;

    /// <summary>The most items one generated page holds.</summary>
    private const int MaxPageSize = 8;

    /// <summary>The longest generated path, in pieces.</summary>
    private const int MaxPieces = 8;

    /// <summary>The Yandex Disk resources path.</summary>
    private const string ResourcesPath = "/v1/disk/resources";

    /// <summary>The scheme Yandex puts at the start of resource paths.</summary>
    private const string DiskScheme = "disk:";

    /// <summary>Path pieces that stress separators, escaping and the scheme text.</summary>
    private static readonly string[] PathPieces = ["a", "b", "é", "/", "/", "\\", " ", "disk:", "&", "+", "%41", "#"];

    /// <summary>Generates folder paths with mixed and trailing separators.</summary>
    private static readonly Gen<string> Paths = Gen.OneOf(PathPieces).List[0, MaxPieces].Select(Join);

    /// <summary>Generates entry names.</summary>
    private static readonly Gen<string> Names = OAuthRedirectGenerators.Values;

    /// <summary>Generates resources whose paths may hold the scheme text anywhere.</summary>
    private static readonly Gen<YandexResource> Resources = Gen.Select(Paths, Names, Gen.OneOf("dir", "file", "DIR", string.Empty), Gen.Long, Gen.DateTimeOffset)
        .Select(static (path, name, type, size, modified) => new YandexResource($"disk:/{path}", type, name, size, modified, null));

    /// <summary>Posts the decoded code, an escaped client identifier and the PKCE verifier that matches the sign-in challenge.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task OAuth_PostsTheDecodedCodeAndBindsPkce() =>
        await Assert.That(static () => Gen.Select(OAuthRedirectGenerators.Values, OAuthRedirectGenerators.Values)
            .SampleAsync(async static ((string Code, string ClientId) input) =>
            {
                var reply = $$"""{"access_token":"{{TestValues.OtherToken}}"}""";
                var handler = new StubHttpHandler().On(HttpMethod.Post, TokenPath, _ => StubHttpHandler.Json(reply));
                using var services = new CloudTestServices(handler);
                services.Configuration.YandexDisk.CodeAuthClientId = input.ClientId;
                var redirect = OAuthRedirectGenerators.ToQuery([("code", input.Code)]);
                var authenticator = new FakeAuthenticator { Query = $"{redirect}&state={{state}}" };
                using var cloud = new YandexDiskCloud(new CloudParameters(), authenticator, services.Configuration.YandexDisk, services.Apis.YandexDisk, services.Apis.YandexOAuth);

                await cloud.OAuth(CancellationToken.None);

                var signIn = authenticator.SignInPages[0];
                var signInQuery = HttpUtility.ParseQueryString(signIn.Query);
                var form = HttpUtility.ParseQueryString(handler.Bodies[0]);
                await Assert.That(signIn.Host).IsEqualTo("oauth.yandex.com");
                await Assert.That(OAuthRedirectGenerators.StateOf(signIn)).IsNotNull();
                await Assert.That(signInQuery[ClientIdKey]).IsEqualTo(input.ClientId);
                await Assert.That(form[ClientIdKey]).IsEqualTo(input.ClientId);
                await Assert.That(form["code"]).IsEqualTo(input.Code);
                await Assert.That(OAuthRedirectGenerators.IsBound(signIn, form["code_verifier"])).IsTrue();
                await Assert.That(cloud.Parameters.Token).IsEqualTo(TestValues.OtherToken);
            })).ThrowsNothing();

    /// <summary>Uses a fresh state for every sign-in.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task OAuth_UsesADifferentStateEachTime() =>
        await Assert.That(static () => Gen.Const(0).SampleAsync(async static _ =>
        {
            var handler = new StubHttpHandler().On(HttpMethod.Post, TokenPath, static _ => StubHttpHandler.Json($$"""{"access_token":"{{TestValues.OtherToken}}"}"""));
            using var services = new CloudTestServices(handler);
            var authenticator = new FakeAuthenticator();
            using var cloud = new YandexDiskCloud(new CloudParameters(), authenticator, services.Configuration.YandexDisk, services.Apis.YandexDisk, services.Apis.YandexOAuth);

            await cloud.OAuth(CancellationToken.None);
            await cloud.OAuth(CancellationToken.None);

            var first = OAuthRedirectGenerators.StateOf(authenticator.SignInPages[0]);
            await Assert.That(first).IsNotNull();
            await Assert.That(OAuthRedirectGenerators.StateOf(authenticator.SignInPages[1])).IsNotNull().And.IsNotEqualTo(first);
        })).ThrowsNothing();

    /// <summary>Rejects any redirect whose state differs and leaves the saved sign-in untouched.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task OAuth_RejectsAnyRedirectWithTheWrongState() =>
        await Assert.That(static () => OAuthRedirectGenerators.Queries.SampleAsync(async static query =>
        {
            var handler = new StubHttpHandler();
            using var services = new CloudTestServices(handler);
            var authenticator = new FakeAuthenticator { Query = query };
            using var cloud = new YandexDiskCloud(new CloudParameters(), authenticator, services.Configuration.YandexDisk, services.Apis.YandexDisk, services.Apis.YandexOAuth);

            var error = await Assert.That(async () => await cloud.OAuth(CancellationToken.None)).ThrowsExactly<InvalidOperationException>();

            await Assert.That(error!.Message).IsEqualTo(StateMismatch);
            await Assert.That(handler.Requests).IsEmpty();
            await Assert.That(cloud.Parameters.Token).IsNull();
            await Assert.That(await cloud.IsAuthorized.FirstAsync()).IsFalse();
        })).ThrowsNothing();

    /// <summary>Throws the redirect's own explanation, or the fixed one, when the state is right but there is no code.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task OAuth_ReportsTheExplanationWhenThereIsNoCode() =>
        await Assert.That(static () => Gen.Select(OAuthRedirectGenerators.Values.Null(), OAuthRedirectGenerators.Values)
            .SampleAsync(async static ((string? Description, string Noise) input) =>
            {
                var handler = new StubHttpHandler();
                using var services = new CloudTestServices(handler);
                List<(string, string)> pairs = [("other", input.Noise)];
                if (input.Description is not null)
                {
                    pairs.Add(("error_description", input.Description));
                }

                var authenticator = new FakeAuthenticator { Query = $"{OAuthRedirectGenerators.ToQuery(pairs)}&state={{state}}" };
                using var cloud = new YandexDiskCloud(new CloudParameters(), authenticator, services.Configuration.YandexDisk, services.Apis.YandexDisk, services.Apis.YandexOAuth);

                var error = await Assert.That(async () => await cloud.OAuth(CancellationToken.None)).ThrowsExactly<InvalidOperationException>();

                await Assert.That(error!.Message).IsEqualTo(input.Description ?? NoCode);
                await Assert.That(handler.Requests).IsEmpty();
            })).ThrowsNothing();

    /// <summary>Follows a boolean model of signed in and out across any run of sign-ins and sign-outs.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task OAuthAndLogout_FollowASignedInModel() =>
        await Assert.That(static () => Gen.Bool.List[0, MaxOperations].SampleAsync(async static operations =>
        {
            var handler = new StubHttpHandler().On(HttpMethod.Post, TokenPath, static _ => StubHttpHandler.Json($$"""{"access_token":"{{TestValues.OtherToken}}"}"""));
            using var services = new CloudTestServices(handler);
            using var cloud = new YandexDiskCloud(new CloudParameters(), new FakeAuthenticator(), services.Configuration.YandexDisk, services.Apis.YandexDisk, services.Apis.YandexOAuth);
            var signedIn = false;

            foreach (var signIn in operations)
            {
                if (signIn)
                {
                    await cloud.OAuth(CancellationToken.None);
                }
                else
                {
                    await cloud.Logout(CancellationToken.None);
                }

                signedIn = signIn;
                await Assert.That(await cloud.IsAuthorized.FirstAsync()).IsEqualTo(signedIn);
                await Assert.That(cloud.Parameters.Token is not null).IsEqualTo(signedIn);
            }

            await Assert.That(handler.Requests.Count).IsLessThanOrEqualTo(operations.Count);
        })).ThrowsNothing();

    /// <summary>Reads every item once, in order, asking for exactly the items already read, and strips only the leading scheme.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task GetFiles_ReadsEveryItemOnceAcrossPages() =>
        await Assert.That(static () => Gen.Select(Resources.List[0, MaxItems], Gen.Int[1, MaxPageSize]).SampleAsync(async static input =>
        {
            var (items, pageSize) = input;
            var handler = new StubHttpHandler().On(HttpMethod.Get, ResourcesPath, request => StubHttpHandler.Json(Page(items, pageSize, items.Count, request)));
            using var services = new CloudTestServices(handler);
            using var cloud = Create(services, TestValues.Token);

            List<FileModel> files = [.. await cloud.GetFiles("/", CancellationToken.None)];

            await Assert.That(files.Count).IsEqualTo(items.Count);
            for (var i = 0; i < files.Count; i++)
            {
                await Assert.That(files[i].Name).IsEqualTo(items[i].Name);
                await Assert.That(files[i].Path).IsEqualTo(items[i].Path[DiskScheme.Length..]);
                await Assert.That(files[i].IsFolder).IsEqualTo(items[i].Type == "dir");
                await Assert.That(files[i].Size).IsEqualTo(items[i].Size);
                await Assert.That(files[i].Modified).IsEqualTo(items[i].Modified);
            }

            var expectedRequests = Math.Max(1, (items.Count + pageSize - 1) / pageSize);
            await Assert.That(handler.Requests.Count).IsEqualTo(expectedRequests);
            for (var i = 0; i < handler.Requests.Count; i++)
            {
                var query = HttpUtility.ParseQueryString(handler.Requests[i].RequestUri!.Query);
                await Assert.That(query["offset"]).IsEqualTo((i * pageSize).ToString(CultureInfo.InvariantCulture));
            }
        })).ThrowsNothing();

    /// <summary>Stops on hostile paging, and returns exactly the items the server sent.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task GetFiles_TerminatesWhateverTheTotalSays() =>
        await Assert.That(static () => Gen.Select(Resources.List[0, MaxItems], Gen.Int[1, MaxPageSize], Gen.Int[-MaxItems, MaxTotal]).SampleAsync(async static input =>
        {
            var (items, pageSize, total) = input;
            var handler = new StubHttpHandler().On(HttpMethod.Get, ResourcesPath, request => StubHttpHandler.Json(Page(items, pageSize, total, request)));
            using var services = new CloudTestServices(handler);
            using var cloud = Create(services, TestValues.Token);

            List<FileModel> files = [.. await cloud.GetFiles("/", CancellationToken.None)];

            var pagesNeeded = Math.Max(1, (total + pageSize - 1) / pageSize);
            await Assert.That(files.Count).IsEqualTo(Math.Min(items.Count, pagesNeeded * pageSize));
            await Assert.That(handler.Requests.Count).IsLessThanOrEqualTo((items.Count / pageSize) + SpareRequests);
        })).ThrowsNothing();

    /// <summary>Sends the normalized folder and the name for create, upload, rename and delete.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task PathOperations_SendTheNormalizedPaths() =>
        await Assert.That(static () => Gen.Select(Paths, Names).Select(static (path, name) => (path.TrimEnd(), name.TrimEnd())).SampleAsync(async static input =>
        {
            // The URI parser on net11.0 drops whitespace at the end of a query value, so the values sent here carry none.
            var (folder, name) = input;
            var handler = new StubHttpHandler()
                .On(HttpMethod.Get, "/v1/disk/resources/upload", static _ => StubHttpHandler.Json("""{"href":"https://uploader.example/put"}"""))
                .On(HttpMethod.Put, "/put", static _ => new(HttpStatusCode.Created))
                .On(HttpMethod.Put, ResourcesPath, static _ => new(HttpStatusCode.Created))
                .On(HttpMethod.Post, "/v1/disk/resources/move", static _ => new(HttpStatusCode.Created))
                .On(HttpMethod.Delete, ResourcesPath, static _ => new(HttpStatusCode.NoContent));
            using var services = new CloudTestServices(handler);
            using var cloud = Create(services, TestValues.Token);
            var normalized = folder.Replace('\\', '/');
            var combined = $"{normalized.TrimEnd('/')}/{name}";

            await cloud.CreateFolder(folder, name, CancellationToken.None);
            await cloud.UploadFile(folder, Stream.Null, name, CancellationToken.None);
            await cloud.RenameFile(folder, name, CancellationToken.None);
            await cloud.Delete(folder, isFolder: true, CancellationToken.None);

            await Assert.That(QueryOf(handler.Requests[0], "path")).IsEqualTo(combined);
            await Assert.That(QueryOf(handler.Requests[1], "path")).IsEqualTo(combined);
            await Assert.That(QueryOf(handler.Requests[3], "from")).IsEqualTo(normalized);
            await Assert.That(QueryOf(handler.Requests[3], "path")).IsEqualTo(normalized[..(normalized.LastIndexOf('/') + 1)] + name);
            await Assert.That(QueryOf(handler.Requests[4], "path")).IsEqualTo(normalized);
        })).ThrowsNothing();

    /// <summary>Refuses every disk call without a token.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task DiskCalls_RequireAToken() =>
        await Assert.That(static () => Gen.Select(Paths, Names).SampleAsync(async static input =>
        {
            var (path, name) = input;
            using var services = new CloudTestServices(new());
            using var cloud = Create(services, token: null);

            _ = await Assert.That(async () => await cloud.GetFiles(path, CancellationToken.None)).ThrowsExactly<InvalidOperationException>();
            _ = await Assert.That(async () => await cloud.DownloadFile(path, Stream.Null, CancellationToken.None)).ThrowsExactly<InvalidOperationException>();
            _ = await Assert.That(async () => await cloud.CreateFolder(path, name, CancellationToken.None)).ThrowsExactly<InvalidOperationException>();
            _ = await Assert.That(async () => await cloud.RenameFile(path, name, CancellationToken.None)).ThrowsExactly<InvalidOperationException>();
            _ = await Assert.That(async () => await cloud.UploadFile(path, Stream.Null, name, CancellationToken.None)).ThrowsExactly<InvalidOperationException>();
            _ = await Assert.That(async () => await cloud.Delete(path, isFolder: false, CancellationToken.None)).ThrowsExactly<InvalidOperationException>();
        })).ThrowsNothing();

    /// <summary>Joins path pieces.</summary>
    /// <param name="pieces">The pieces.</param>
    /// <returns>The path.</returns>
    private static string Join(List<string> pieces)
    {
        var builder = new StringBuilder();
        foreach (var piece in pieces)
        {
            _ = builder.Append(piece);
        }

        return builder.ToString();
    }

    /// <summary>Reads one query value from a request.</summary>
    /// <param name="request">The request.</param>
    /// <param name="key">The query key.</param>
    /// <returns>The decoded value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string? QueryOf(HttpRequestMessage request, string key) => HttpUtility.ParseQueryString(request.RequestUri!.Query)[key];

    /// <summary>Builds the reply for one page, as a server that honours the offset and limit would.</summary>
    /// <param name="items">Every item in the folder.</param>
    /// <param name="pageSize">The number of items a page holds.</param>
    /// <param name="total">The total the reply claims.</param>
    /// <param name="request">The request, which carries the offset.</param>
    /// <returns>The reply JSON.</returns>
    private static string Page(List<YandexResource> items, int pageSize, int total, HttpRequestMessage request)
    {
        var offset = int.Parse(QueryOf(request, "offset")!, CultureInfo.InvariantCulture);
        List<YandexResource> page = [];
        for (var i = offset; i < Math.Min(items.Count, offset + pageSize); i++)
        {
            page.Add(items[i]);
        }

        YandexResource folder = new("disk:/", "dir", "disk", 0, default, new(page, total));
        return JsonSerializer.Serialize(folder, YandexJsonContext.Default.YandexResource);
    }
}
