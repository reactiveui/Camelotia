// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Text.Json;
using Camelotia.Presentation.AppState;
using Camelotia.Services.Models;
using CsCheck;
using DynamicData;

namespace Camelotia.Tests.Presentation;

/// <summary>Checks that the saved app state survives a JSON round trip for any content.</summary>
public sealed class MainStateTests
{
    /// <summary>The longest text the tests generate.</summary>
    private const int MaxTextLength = 24;

    /// <summary>The most providers one generated state holds.</summary>
    private const int MaxClouds = 4;

    /// <summary>Printable ASCII plus characters JSON must escape and characters outside ASCII.</summary>
    private const string TextCharacters = " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~\n\té€中";

    /// <summary>Generates any text a user could type into a form.</summary>
    private static readonly Gen<string> Text = Gen.String[Gen.Char[TextCharacters], 0, MaxTextLength];

    /// <summary>Generates text that may be missing.</summary>
    private static readonly Gen<string?> OptionalText = Gen.Select(Gen.Bool, Text, static (has, text) => has ? text : null);

    /// <summary>Generates a provider type that may be missing.</summary>
    private static readonly Gen<CloudType?> OptionalType = Gen.Select(Gen.Bool, Gen.Enum<CloudType>(), static (has, type) => has ? type : (CloudType?)null);

    /// <summary>Generates one saved provider with arbitrary field values.</summary>
    private static readonly Gen<CloudState> Clouds = Gen.Select(
        Gen.Select(Gen.Guid, Gen.DateTimeOffset, Gen.Enum<CloudType>()),
        Gen.Select(Text, OptionalText, OptionalText),
        Gen.Select(Text, Text, Text, Text),
        Gen.Bool,
        static (identity, strings, form, visible) => new CloudState
        {
            Id = identity.Item1,
            Created = identity.Item2,
            Type = identity.Item3,
            CurrentPath = strings.Item1,
            User = strings.Item2,
            Token = strings.Item3,
            CreateFolderState = new() { Name = form.Item1, IsVisible = visible },
            RenameFileState = new() { NewName = form.Item2 },
            AuthState = new()
            {
                DirectAuthState = new() { Username = form.Item3, Password = form.Item4 },
                HostAuthState = new() { Username = form.Item1, Password = form.Item2, Address = form.Item3, Port = form.Item4 },
            },
        });

    /// <summary>Restores every saved provider and selection after a serialize and deserialize.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task MainState_RoundTripsThroughJson() =>
        await Assert.That(static () => Gen.Select(Clouds.List[0, MaxClouds], OptionalType, Gen.Guid).SampleAsync(async static ((List<CloudState> Clouds, CloudType? Type, Guid Selected) input) =>
        {
            using var state = new MainState { SelectedSupportedType = input.Type, SelectedProviderId = input.Selected };
            state.Clouds.AddOrUpdate(input.Clouds);

            var json = JsonSerializer.Serialize(state, AppStateJsonContext.Default.MainState);
            using var loaded = JsonSerializer.Deserialize(json, AppStateJsonContext.Default.MainState)!;

            await Assert.That(loaded.SelectedSupportedType).IsEqualTo(input.Type);
            await Assert.That(loaded.SelectedProviderId).IsEqualTo(input.Selected);
            await Assert.That(JsonSerializer.Serialize(loaded, AppStateJsonContext.Default.MainState)).IsEqualTo(json);
            await Assert.That(loaded.Clouds.Count).IsEqualTo(state.Clouds.Count);
            foreach (var expected in state.Clouds.Items)
            {
                var actual = loaded.Clouds.Lookup(expected.Id).Value;
                await Assert.That(actual.Created).IsEqualTo(expected.Created);
                await Assert.That(actual.Type).IsEqualTo(expected.Type);
                await Assert.That(actual.CurrentPath).IsEqualTo(expected.CurrentPath);
                await Assert.That(actual.User).IsEqualTo(expected.User);
                await Assert.That(actual.Token).IsEqualTo(expected.Token);
                await Assert.That(actual.CreateFolderState.Name).IsEqualTo(expected.CreateFolderState.Name);
                await Assert.That(actual.CreateFolderState.IsVisible).IsEqualTo(expected.CreateFolderState.IsVisible);
                await Assert.That(actual.RenameFileState.NewName).IsEqualTo(expected.RenameFileState.NewName);
                await Assert.That(actual.AuthState.DirectAuthState.Username).IsEqualTo(expected.AuthState.DirectAuthState.Username);
                await Assert.That(actual.AuthState.DirectAuthState.Password).IsEqualTo(expected.AuthState.DirectAuthState.Password);
                await Assert.That(actual.AuthState.HostAuthState.Username).IsEqualTo(expected.AuthState.HostAuthState.Username);
                await Assert.That(actual.AuthState.HostAuthState.Password).IsEqualTo(expected.AuthState.HostAuthState.Password);
                await Assert.That(actual.AuthState.HostAuthState.Port).IsEqualTo(expected.AuthState.HostAuthState.Port);
                await Assert.That(actual.AuthState.HostAuthState.Address).IsEqualTo(expected.AuthState.HostAuthState.Address);
            }
        })).ThrowsNothing();
}
