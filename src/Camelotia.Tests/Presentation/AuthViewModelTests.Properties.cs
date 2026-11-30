// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Globalization;
using Camelotia.Presentation.AppState;
using Camelotia.Presentation.ViewModels;
using Camelotia.Tests.Fakes;
using Camelotia.Tests.Infrastructure;
using CsCheck;
using ReactiveUI.Primitives;

namespace Camelotia.Tests.Presentation;

/// <summary>Property tests for the sign-in view models.</summary>
public sealed partial class AuthViewModelTests
{
    /// <summary>The longest sequence of provider changes or sign-in attempts one test runs.</summary>
    private const int MaxSteps = 10;

    /// <summary>The message a failing sign-in reports.</summary>
    private const string Failure = "denied";

    /// <summary>Typed text: empty, blank, plain, padded and outside ASCII.</summary>
    private static readonly Gen<string> Texts = Gen.OneOf(string.Empty, " ", "\t", "user", " user ", "pässwörd", "a b");

    /// <summary>Typed ports: blank, valid, signed, padded, out of range, outside ASCII and not whole numbers.</summary>
    private static readonly Gen<string> Ports = Gen.OneOf(string.Empty, " ", "80", "+80", "-1", "99999999999", "٣", " 8080 ", "1_0", "0x10", "8.0", "2147483647", "2147483648", "65536");

    /// <summary>Allows the host sign-in exactly when the user name, password and address have text and the port is a whole number, and sends the exact values.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task HostAuth_ValidatesTheTypedValues() =>
        await Assert.That(static () => Gen.Select(Texts, Texts, Texts, Ports).SampleAsync(async static input =>
        {
            var (username, password, address, port) = input;
            using var cloud = new FakeCloud();
            using var model = new HostAuthViewModel(new(), cloud) { Username = username, Password = password, Address = address, Port = port };
            var parsed = int.TryParse(port, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number);
            var expected = !string.IsNullOrWhiteSpace(username) && !string.IsNullOrWhiteSpace(password) && !string.IsNullOrWhiteSpace(address) && parsed;

            await Assert.That(model.Login.CanRunNow()).IsEqualTo(expected);
            await RunWhen(expected, model.Login);

            List<string> expectedCalls = expected ? [$"HostAuth {address} {number} {username} {password}"] : [];
            await Assert.That(cloud.Calls).IsEquivalentTo(expectedCalls);
            await Assert.That(model.HasErrorMessage).IsFalse();
        })).ThrowsNothing();

    /// <summary>Allows the direct sign-in exactly when both fields have text, and sends the exact values.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task DirectAuth_ValidatesTheTypedValues() =>
        await Assert.That(static () => Gen.Select(Texts, Texts).SampleAsync(async static input =>
        {
            var (username, password) = input;
            using var cloud = new FakeCloud();
            using var model = new DirectAuthViewModel(new(), cloud) { Username = username, Password = password };
            var expected = !string.IsNullOrWhiteSpace(username) && !string.IsNullOrWhiteSpace(password);

            await Assert.That(model.Login.CanRunNow()).IsEqualTo(expected);
            await RunWhen(expected, model.Login);

            List<string> expectedCalls = expected ? [$"DirectAuth {username} {password}"] : [];
            await Assert.That(cloud.Calls).IsEquivalentTo(expectedCalls);
        })).ThrowsNothing();

    /// <summary>Starts from the saved values and saves every value typed afterwards.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Forms_StartFromAndSaveEveryTypedValue() =>
        await Assert.That(static () => Gen.Select(Texts, Texts, Texts, Ports, Texts, Texts).SampleAsync(async static input =>
        {
            var (username, password, address, port, nextUser, nextPassword) = input;
            using var cloud = new FakeCloud();
            var directState = new DirectAuthState { Username = username, Password = password };
            var hostState = new HostAuthState { Username = username, Password = password, Address = address, Port = port };
            using var direct = new DirectAuthViewModel(directState, cloud);
            using var host = new HostAuthViewModel(hostState, cloud);

            await Assert.That((direct.Username, direct.Password)).IsEqualTo((username, password));
            await Assert.That((host.Username, host.Password, host.Address, host.Port)).IsEqualTo((username, password, address, port));

            direct.Username = nextUser;
            direct.Password = nextPassword;
            host.Username = nextUser;
            host.Password = nextPassword;
            host.Address = nextUser;
            host.Port = nextPassword;

            await Assert.That((directState.Username, directState.Password)).IsEqualTo((nextUser, nextPassword));
            await Assert.That((hostState.Username, hostState.Password, hostState.Address, hostState.Port)).IsEqualTo((nextUser, nextPassword, nextUser, nextPassword));
        })).ThrowsNothing();

    /// <summary>Follows the last value the provider reports, with anonymous as its opposite.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task AuthViewModel_FollowsTheLastProviderValue() =>
        await Assert.That(static () => Gen.Bool.List[1, MaxSteps].SampleAsync(async static values =>
        {
            using var cloud = new FakeCloud();
            using var model = new AuthViewModel(new DirectAuthViewModel(new(), cloud), new HostAuthViewModel(new(), cloud), new OAuthViewModel(cloud), cloud);

            foreach (var value in values)
            {
                cloud.SetAuthorized(value);

                await Assert.That(model.IsAuthenticated).IsEqualTo(value);
                await Assert.That(model.IsAnonymous).IsEqualTo(!value);
            }
        })).ThrowsNothing();

    /// <summary>Reports an error after each failed sign-in and none after the next success, for the direct and browser sign-ins.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task SignIns_ReportOnlyTheLatestOutcome() =>
        await Assert.That(static () => Gen.Bool.List[1, MaxSteps].SampleAsync(async static outcomes =>
        {
            var failing = false;
            using var cloud = new FakeCloud { Operation = _ => failing ? Task.FromException(new InvalidOperationException(Failure)) : Task.CompletedTask };
            using var direct = new DirectAuthViewModel(new() { Username = "user", Password = "secret" }, cloud);
            using var oauth = new OAuthViewModel(cloud);

            foreach (var fails in outcomes)
            {
                failing = fails;
                await direct.Login.RunAsync(RxVoid.Default);
                await oauth.Login.RunAsync(RxVoid.Default);

                await Assert.That(direct.HasErrorMessage).IsEqualTo(fails);
                await Assert.That(oauth.HasErrorMessage).IsEqualTo(fails);
                await Assert.That(!fails || direct.ErrorMessage == Failure).IsTrue();
                await Assert.That(!fails || oauth.ErrorMessage == Failure).IsTrue();
            }
        })).ThrowsNothing();

    /// <summary>Runs a command only when it is expected to be allowed.</summary>
    /// <param name="run">Whether to run the command.</param>
    /// <param name="command">The command.</param>
    /// <returns>A task that completes when the command finishes, or at once when it is not run.</returns>
    private static Task RunWhen(bool run, ReactiveUI.ReactiveCommand<RxVoid, RxVoid> command) => run ? command.RunAsync(RxVoid.Default) : Task.CompletedTask;
}
