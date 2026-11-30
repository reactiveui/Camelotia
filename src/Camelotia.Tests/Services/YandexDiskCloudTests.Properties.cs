// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Web;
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
}
