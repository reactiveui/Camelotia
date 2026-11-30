// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using Camelotia.Services;
using Camelotia.Services.Models;
using Camelotia.Tests.Infrastructure;
using CsCheck;
using ReactiveUI.Primitives;

namespace Camelotia.Tests.Services;

/// <summary>Property tests for <see cref="CloudFactory"/> and the sign-in defaults of the providers it creates.</summary>
public sealed partial class CloudFactoryTests
{
    /// <summary>Saved user and token text the providers see: missing, empty, blank or real.</summary>
    private static readonly Gen<string?> Credential = Gen.OneOf(null, string.Empty, " ", "\t\r\n", "text", " text ");

    /// <summary>Generates saved parameters for any defined provider type.</summary>
    private static readonly Gen<CloudParameters> AnyParameters =
        Gen.Select(Gen.OneOf(Enum.GetValues<CloudType>()), Gen.Guid, Gen.DateTimeOffset, Credential, Credential)
            .Select(static (type, id, created, user, token) => new CloudParameters { Type = type, Id = id, Created = created, User = user, Token = token });

    /// <summary>The schemes a sign-in page must not use.</summary>
    private static readonly Gen<string> InsecureSchemes = Gen.OneOf("http", "ftp", "ws", "wss", "file", "ldap", "news");

    /// <summary>Creates a provider of the named type that keeps the parameters, id, creation time and name for any saved values.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task CreateCloud_KeepsTheParametersForAnyType() =>
        await Assert.That(static () => AnyParameters.SampleAsync(async static parameters =>
        {
            using var services = new CloudTestServices(new());

            var cloud = services.Factory.CreateCloud(parameters);

            await Assert.That(cloud.Parameters).IsSameReferenceAs(parameters);
            await Assert.That(cloud.Id).IsEqualTo(parameters.Id);
            await Assert.That(cloud.Created).IsEqualTo(parameters.Created);
            await Assert.That(cloud.Name).IsEqualTo(parameters.Type.ToString());
            (cloud as IDisposable)?.Dispose();
        })).ThrowsNothing();

    /// <summary>Rejects any provider type that is not defined.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task CreateCloud_RejectsAnyUndefinedType() =>
        await Assert.That(static () => Gen.Int.Where(static value => !Enum.IsDefined((CloudType)value)).SampleAsync(async static value =>
        {
            using var services = new CloudTestServices(new());
            CloudParameters parameters = new() { Type = (CloudType)value };

            _ = await Assert.That(() => services.Factory.CreateCloud(parameters)).ThrowsExactly<ArgumentOutOfRangeException>();
        })).ThrowsNothing();

    /// <summary>Returns the supported list it was given, for any subset of provider types.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task SupportedClouds_ReturnsAnyCustomListUnchanged() =>
        await Assert.That(static () => Gen.OneOf(Enum.GetValues<CloudType>()).List[0, Enum.GetValues<CloudType>().Length].SampleAsync(async static supported =>
        {
            using var services = new CloudTestServices(new());
            var factory = new CloudFactory(services.Configuration, services.Authenticator, services.Cache, services.Apis, supported);

            await Assert.That(factory.SupportedClouds).IsSameReferenceAs(supported);
            await Assert.That(factory.SupportedClouds).IsEquivalentTo(supported);
        })).ThrowsNothing();

    /// <summary>Refuses a sign-in page whose scheme is not https and never opens the browser.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task ReceiveRedirect_RejectsAnyInsecureScheme() =>
        await Assert.That(static () => Gen.Select(InsecureSchemes, PathGenerators.EntryNames).SampleAsync(async static input =>
        {
            var (scheme, path) = input;
            var opened = false;
            var authenticator = new LoopbackBrowserAuthenticator(_ => opened = true);
            Uri signIn = new($"{scheme}://sign-in.example/{Uri.EscapeDataString(path)}");
            Uri redirect = new("http://127.0.0.1:1/");

            _ = await Assert.That(async () => await authenticator.ReceiveRedirect(signIn, redirect, CancellationToken.None)).ThrowsExactly<ArgumentException>();

            await Assert.That(opened).IsFalse();
        })).ThrowsNothing();

    /// <summary>Picks explorer on Windows whatever the macOS flag says, then open on macOS, then xdg-open.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task GetUrlOpener_FollowsThePlatformPrecedence() =>
        await Assert.That(static () => Gen.Select(Gen.Bool, Gen.Bool).SampleAsync(async static ((bool IsWindows, bool IsMacOS) input) =>
        {
            var expected = "xdg-open";
            if (input.IsWindows)
            {
                expected = "explorer.exe";
            }
            else if (input.IsMacOS)
            {
                expected = "open";
            }

            await Assert.That(LoopbackBrowserAuthenticator.GetUrlOpener(input.IsWindows, input.IsMacOS)).IsEqualTo(expected);
        })).ThrowsNothing();

    /// <summary>Starts signed in by each provider's own rule: Yandex needs a token, VK a token and user, GitHub a user and a token.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task CreateCloud_StartsSignedInByEachProvidersRule() =>
        await Assert.That(static () => Gen.Select(Credential, Credential).SampleAsync(async static input =>
        {
            var (user, token) = input;
            using var services = new CloudTestServices(new());

            var yandex = services.Factory.CreateCloud(new() { Type = CloudType.Yandex, User = user, Token = token });
            var vk = services.Factory.CreateCloud(new() { Type = CloudType.VkDocs, User = user, Token = token });
            var gitHub = services.Factory.CreateCloud(new() { Type = CloudType.GitHub, User = user, Token = token });

            await Assert.That(await yandex.IsAuthorized.FirstAsync()).IsEqualTo(!string.IsNullOrWhiteSpace(token));
            await Assert.That(await vk.IsAuthorized.FirstAsync()).IsEqualTo(!string.IsNullOrWhiteSpace(token) && !string.IsNullOrWhiteSpace(user));
            await Assert.That(await gitHub.IsAuthorized.FirstAsync()).IsEqualTo(user is not null && !string.IsNullOrWhiteSpace(token));
            (yandex as IDisposable)?.Dispose();
            (vk as IDisposable)?.Dispose();
            (gitHub as IDisposable)?.Dispose();
        })).ThrowsNothing();
}
