// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using Camelotia.Presentation.AppState;
using Camelotia.Presentation.Extensions;
using Camelotia.Presentation.Interfaces;
using Camelotia.Services.Models;
using Camelotia.Tests.Fakes;
using Camelotia.Tests.Infrastructure;
using CsCheck;
using ReactiveUI.Primitives;

namespace Camelotia.Tests.Presentation;

/// <summary>Property tests for <see cref="Camelotia.Presentation.ViewModels.CloudViewModel"/>.</summary>
public sealed partial class CloudViewModelTests
{
    /// <summary>The root path.</summary>
    private const string Root = "/";

    /// <summary>The most pieces one generated path holds.</summary>
    private const int MaxPieces = 8;

    /// <summary>The most entries one generated listing holds.</summary>
    private const int MaxEntries = 8;

    /// <summary>The most navigation steps one generated sequence holds.</summary>
    private const int MaxSteps = 10;

    /// <summary>The step that sets the path.</summary>
    private const int SetPathStep = 0;

    /// <summary>The step that opens a listed folder.</summary>
    private const int OpenStep = 1;

    /// <summary>The step that goes back.</summary>
    private const int BackStep = 2;

    /// <summary>The number of letters in the alphabet, for drive letters.</summary>
    private const int Letters = 26;

    /// <summary>The path pieces: separators of both kinds, a drive and names.</summary>
    private static readonly string[] PathPieces = ["a", "b", "/", "\\", "C:", "docs", "//"];

    /// <summary>The names entries get, which differ by case and by digits so ordinal ordering matters.</summary>
    private static readonly string[] EntryNames = ["a", "B", "b", "é", "Z", "10", "2", "docs"];

    /// <summary>The paths the set-path step moves to.</summary>
    private static readonly string[] TargetPaths = [Root, "/a", "/a/b", "/c", "/a/b/c"];

    /// <summary>Generates the start folders providers use.</summary>
    private static readonly Gen<string> InitialPaths = Gen.OneOf(string.Empty, Root);

    /// <summary>Generates paths built from separators, a drive prefix and names.</summary>
    private static readonly Gen<string> AnyPaths = Gen.OneOf(PathPieces).List[0, MaxPieces].Select(Join);

    /// <summary>Generates listing entries: a name index, whether it is a folder and a path index.</summary>
    private static readonly Gen<(int Name, bool IsFolder, int Path)> Entries = Gen.Select(Gen.Int[0, EntryNames.Length - 1], Gen.Bool, Gen.Int[0, MaxEntries]);

    /// <summary>Goes back until it cannot, and every step is shorter than the one before it or lands on the start folder, and stays a prefix.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Back_TerminatesWithShorterPrefixesOrTheStartFolder() =>
        await Assert.That(static () => Gen.Select(InitialPaths, AnyPaths).SampleAsync(async static input =>
        {
            var (initialPath, path) = input;
            using var cloud = new FakeCloud { InitialPath = initialPath };
            cloud.SetAuthorized(true);
            using var model = ViewModelBuilder.CreateCloudViewModel(new CloudState { CurrentPath = path }, cloud, new FakeFileManager());
            var current = model.CurrentPath;
            var steps = 0;

            while (model.Back.CanRunNow() && steps <= path.Length)
            {
                await model.Back.RunAsync(RxVoid.Default);

                var next = model.CurrentPath;
                await Assert.That(next == initialPath || next.Length < current.Length).IsTrue();
                await Assert.That(next == initialPath || current.StartsWith(next, StringComparison.Ordinal)).IsTrue();
                current = next;
                steps++;
            }

            await Assert.That(model.Back.CanRunNow()).IsFalse();
            await Assert.That(steps).IsLessThanOrEqualTo(path.Length);
        })).ThrowsNothing();

    /// <summary>Keeps the separator of a Windows drive root and goes to the root from a top-level folder.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Back_KeepsTheDriveRootSeparator() =>
        await Assert.That(static () => Gen.Select(Gen.Int[0, Letters - 1], Gen.OneOf(EntryNames), Gen.OneOf(EntryNames)).SampleAsync(async static input =>
        {
            var (letter, first, second) = input;
            var drive = $"{(char)('A' + letter)}:\\";
            using var cloud = new FakeCloud { InitialPath = string.Empty };
            cloud.SetAuthorized(true);
            using var model = ViewModelBuilder.CreateCloudViewModel(new CloudState { CurrentPath = $"{drive}{first}\\{second}" }, cloud, new FakeFileManager());

            await model.Back.RunAsync(RxVoid.Default);
            await Assert.That(model.CurrentPath).IsEqualTo($"{drive}{first}");
            await model.Back.RunAsync(RxVoid.Default);
            await Assert.That(model.CurrentPath).IsEqualTo(drive);

            await model.SetPath.RunAsync($"/{first}");
            await model.Back.RunAsync(RxVoid.Default);
            await Assert.That(model.CurrentPath).IsEqualTo(Root);
        })).ThrowsNothing();

    /// <summary>Lists folders before files, then by ordinal name, and keeps every entry.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Refresh_SortsFoldersFirstThenByOrdinalName() =>
        await Assert.That(static () => Entries.List[0, MaxEntries].SampleAsync(async static entries =>
        {
            using var cloud = new FakeCloud { InitialPath = Root };
            cloud.Files = _ => entries.ConvertAll(static entry => ToModel(entry.Name, entry.IsFolder, entry.Path));
            cloud.SetAuthorized(true);
            using var model = ViewModelBuilder.CreateCloudViewModel(new(), cloud, new FakeFileManager());

            await model.Refresh.RunAsync(RxVoid.Default);

            List<IFileViewModel> files = [.. model.Files];
            await Assert.That(files.Count == entries.Count || entries.Count == 0).IsTrue();
            for (var i = 1; i < files.Count; i++)
            {
                var previous = files[i - 1];
                var next = files[i];
                await Assert.That(previous.IsFolder || !next.IsFolder).IsTrue();
                await Assert.That(previous.IsFolder != next.IsFolder || string.CompareOrdinal(previous.Name, next.Name) <= 0).IsTrue();
            }

            var expected = entries.ConvertAll(static entry => $"{entry.IsFolder}|{EntryNames[entry.Name]}|/{entry.Path}");
            var actual = files.ConvertAll(static file => $"{file.IsFolder}|{file.Name}|{file.Path}");
            expected.Sort(StringComparer.Ordinal);
            actual.Sort(StringComparer.Ordinal);
            await Assert.That(actual).IsEquivalentTo(entries.Count == 0 ? [] : expected);
        })).ThrowsNothing();

    /// <summary>Keeps the same listing instance for an identical refresh, and replaces it when a path or a date changes.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Refresh_ReplacesTheListingOnlyWhenAnEntryChanges() =>
        await Assert.That(static () => Gen.Select(Entries.List[1, MaxEntries], Gen.Bool).SampleAsync(async static input =>
        {
            var (entries, changePath) = input;
            var changed = false;
            using var cloud = new FakeCloud { InitialPath = Root };
            cloud.Files = _ =>
            {
                var models = entries.ConvertAll(static entry => ToModel(entry.Name, entry.IsFolder, entry.Path));
                if (changed)
                {
                    models[0].Path = changePath ? "/changed" : models[0].Path;
                    models[0].Modified = changePath ? models[0].Modified : TestValues.Moment;
                }

                return models;
            };
            cloud.SetAuthorized(true);
            using var model = ViewModelBuilder.CreateCloudViewModel(new(), cloud, new FakeFileManager());

            await model.Refresh.RunAsync(RxVoid.Default);
            var first = model.Files;
            await model.Refresh.RunAsync(RxVoid.Default);
            await Assert.That(model.Files).IsSameReferenceAs(first);

            changed = true;
            await model.Refresh.RunAsync(RxVoid.Default);
            await Assert.That(ReferenceEquals(model.Files, first)).IsFalse();
        })).ThrowsNothing();

    /// <summary>Keeps the current path equal to a model across any run of set-path, open and back steps, mirrors it in the saved state and clears the selection.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Navigation_FollowsAPathModel() =>
        await Assert.That(static () => Gen.Select(Gen.Int[SetPathStep, BackStep], Gen.OneOf(TargetPaths)).List[0, MaxSteps].SampleAsync(async static steps =>
        {
            using var cloud = new FakeCloud { InitialPath = Root };
            cloud.Files = static path => [new() { Name = "sub", Path = $"{path.TrimEnd('/')}/sub", IsFolder = true }];
            cloud.SetAuthorized(true);
            var state = new CloudState();
            using var model = ViewModelBuilder.CreateCloudViewModel(state, cloud, new FakeFileManager());
            var expected = Root;

            foreach (var (kind, target) in steps)
            {
                if (kind == SetPathStep)
                {
                    await model.SetPath.RunAsync(target);
                    expected = target;
                }
                else if (kind == OpenStep)
                {
                    await model.Refresh.RunAsync(RxVoid.Default);
                    List<IFileViewModel> listed = [.. model.Files];
                    model.SelectedFile = listed[0];
                    await model.Open.RunAsync(RxVoid.Default);
                    expected = $"{expected.TrimEnd('/')}/sub";
                }
                else if (model.Back.CanRunNow())
                {
                    await model.Back.RunAsync(RxVoid.Default);
                    var trimmed = expected.TrimEnd('/');
                    var split = trimmed.LastIndexOf('/');
                    expected = split <= 0 ? Root : trimmed[..split];
                }

                await Assert.That(model.CurrentPath).IsEqualTo(expected);
                await Assert.That(state.CurrentPath).IsEqualTo(expected);
                await Assert.That(model.SelectedFile).IsNull();
            }
        })).ThrowsNothing();

    /// <summary>Shows Unknown for a provider with no size and the byte text for any size.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Size_ShowsUnknownOnlyWithoutAProviderSize() =>
        await Assert.That(static () => Gen.Bool.Select(Gen.Long).SampleAsync(async static input =>
        {
            var (hasSize, size) = input;
            using var cloud = new FakeCloud { Size = hasSize ? size : null };
            using var model = ViewModelBuilder.CreateCloudViewModel(new(), cloud, new FakeFileManager());

            await Assert.That(model.Size).IsEqualTo(hasSize ? size.ByteSizeToString() : "Unknown");
        })).ThrowsNothing();

    /// <summary>Creates a listing entry.</summary>
    /// <param name="name">The index of the name.</param>
    /// <param name="isFolder">Whether the entry is a folder.</param>
    /// <param name="path">The number the path ends with.</param>
    /// <returns>The entry.</returns>
    private static FileModel ToModel(int name, bool isFolder, int path) => new() { Name = EntryNames[name], Path = $"/{path}", IsFolder = isFolder };

    /// <summary>Joins path pieces.</summary>
    /// <param name="pieces">The pieces.</param>
    /// <returns>The path.</returns>
    private static string Join(List<string> pieces)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var piece in pieces)
        {
            _ = builder.Append(piece);
        }

        return builder.ToString();
    }
}
