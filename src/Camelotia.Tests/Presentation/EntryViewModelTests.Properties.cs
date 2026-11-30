// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Globalization;
using Camelotia.Presentation.Extensions;
using Camelotia.Presentation.Interfaces;
using Camelotia.Presentation.ViewModels;
using Camelotia.Services.Models;
using Camelotia.Tests.Infrastructure;
using CsCheck;

namespace Camelotia.Tests.Presentation;

/// <summary>Property tests for <see cref="FileViewModel"/> and <see cref="FolderViewModel"/>.</summary>
public sealed partial class EntryViewModelTests
{
    /// <summary>The most children one generated folder holds.</summary>
    private const int MaxChildren = 3;

    /// <summary>The deepest generated folder tree.</summary>
    private const int MaxDepth = 3;

    /// <summary>The number of providers the equality pool uses.</summary>
    private const int ProviderCount = 2;

    /// <summary>The offset of the second time in the pool, which is the same instant as the first.</summary>
    private const int OffsetHours = 5;

    /// <summary>The number of seconds that separates the third time in the pool from the first.</summary>
    private const int ShiftSeconds = 1;

    /// <summary>The number of entries compared at once, which is enough to check transitivity.</summary>
    private const int Trio = 3;

    /// <summary>Entry paths from a small pool, so generated entries collide.</summary>
    private static readonly string[] Paths = ["/a", "/b"];

    /// <summary>Names from a small pool.</summary>
    private static readonly string[] Names = ["n", "m", "docs"];

    /// <summary>Times from a small pool: none, one, the same instant at another offset, and a different instant.</summary>
    private static readonly DateTimeOffset?[] Times =
    [
        null,
        TestValues.Moment,
        TestValues.Moment.ToOffset(TimeSpan.FromHours(OffsetHours)),
        TestValues.Moment.AddSeconds(ShiftSeconds),
    ];

    /// <summary>Generates file entries by the indexes of their path, time, provider and name, and their size.</summary>
    private static readonly Gen<(int Path, int Time, int Provider, int Name, long Size, bool IsFolder)> FileKeys =
        Gen.Select(Gen.Int[0, Paths.Length - 1], Gen.Int[0, Times.Length - 1], Gen.Int[0, ProviderCount - 1], Gen.Int[0, Names.Length - 1], Gen.Long, Gen.Bool);

    /// <summary>Generates folder entries by the indexes of their name, path and provider.</summary>
    private static readonly Gen<(int Name, int Path, int Provider)> FolderKeys =
        Gen.Select(Gen.Int[0, Names.Length - 1], Gen.Int[0, Paths.Length - 1], Gen.Int[0, ProviderCount - 1]);

    /// <summary>Generates folder trees.</summary>
    private static readonly Gen<FolderModel> Trees = Tree(MaxDepth);

    /// <summary>Makes entry equality an equivalence over path, instant and provider, with equal entries sharing a hash code and Name and Size ignored.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task FileViewModel_EqualityIsAnEquivalenceOverPathTimeAndProvider() =>
        await Assert.That(() => FileKeys.List[Trio, Trio].SampleAsync(async keys =>
        {
            ICloudViewModel[] providers = [_owner, _other];
            var entries = keys.ConvertAll(key => new FileViewModel(providers[key.Provider], new()
            {
                Name = Names[key.Name],
                Path = Paths[key.Path],
                Modified = Times[key.Time],
                Size = key.Size,
                IsFolder = key.IsFolder,
            }));

            for (var i = 0; i < Trio; i++)
            {
                await Assert.That(entries[i].Equals(entries[i])).IsTrue();
                for (var j = 0; j < Trio; j++)
                {
                    var expected = keys[i].Path == keys[j].Path && Times[keys[i].Time] == Times[keys[j].Time] && keys[i].Provider == keys[j].Provider;
                    await Assert.That(entries[i].Equals(entries[j])).IsEqualTo(expected);
                    await Assert.That(entries[i].Equals(entries[j])).IsEqualTo(entries[j].Equals(entries[i]));
                    await Assert.That(!expected || entries[i].GetHashCode() == entries[j].GetHashCode()).IsTrue();
                    for (var k = 0; k < Trio; k++)
                    {
                        await Assert.That(!(entries[i].Equals(entries[j]) && entries[j].Equals(entries[k])) || entries[i].Equals(entries[k])).IsTrue();
                    }
                }
            }
        })).ThrowsNothing();

    /// <summary>Makes folder equality an equivalence over name, path and provider, with equal folders sharing a hash code.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task FolderViewModel_EqualityIsAnEquivalenceOverNamePathAndProvider() =>
        await Assert.That(() => FolderKeys.List[Trio, Trio].SampleAsync(async keys =>
        {
            ICloudViewModel[] providers = [_owner, _other];
            var entries = keys.ConvertAll(key => new FolderViewModel(providers[key.Provider], new(Paths[key.Path], Names[key.Name])));

            for (var i = 0; i < Trio; i++)
            {
                await Assert.That(entries[i].Equals(entries[i])).IsTrue();
                for (var j = 0; j < Trio; j++)
                {
                    var expected = keys[i] == keys[j];
                    await Assert.That(entries[i].Equals(entries[j])).IsEqualTo(expected);
                    await Assert.That(entries[i].Equals(entries[j])).IsEqualTo(entries[j].Equals(entries[i]));
                    await Assert.That(!expected || entries[i].GetHashCode() == entries[j].GetHashCode()).IsTrue();
                }
            }
        })).ThrowsNothing();

    /// <summary>Builds a children tree with the same shape, names and paths as the model tree.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task FolderViewModel_BuildsATreeLikeTheModel() =>
        await Assert.That(() => Trees.SampleAsync(async tree =>
            await Assert.That(Matches(new FolderViewModel(_owner, tree), tree)).IsTrue())).ThrowsNothing();

    /// <summary>Shows Unknown only for a zero size, the byte text otherwise, and the fixed text only for a missing date.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task FileViewModel_ShowsTheFallbacksOnlyWhenTheValueIsMissing() =>
        await Assert.That(() => FileKeys.SampleAsync(async key =>
        {
            var time = Times[key.Time];
            var entry = new FileViewModel(_owner, new() { Name = Names[key.Name], Path = Paths[key.Path], Modified = time, Size = key.Size, IsFolder = key.IsFolder });

            await Assert.That(entry.Size).IsEqualTo(key.Size == 0 ? "Unknown" : key.Size.ByteSizeToString());
            await Assert.That(entry.IsFile).IsEqualTo(!key.IsFolder);
            await Assert.That(entry.IsFolder).IsEqualTo(key.IsFolder);
            await Assert.That(entry.Modified).IsEqualTo(time is { } moment ? moment.ToString(CultureInfo.InvariantCulture) : "A long time ago");
        })).ThrowsNothing();

    /// <summary>Generates a folder tree of at most a depth.</summary>
    /// <param name="depth">The deepest level below the root.</param>
    /// <returns>The generator.</returns>
    private static Gen<FolderModel> Tree(int depth) =>
        depth == 0
            ? Gen.Select(Gen.OneOf(Names), Gen.OneOf(Paths)).Select(static (name, path) => new FolderModel(path, name))
            : Gen.Select(Gen.OneOf(Names), Gen.OneOf(Paths), Tree(depth - 1).List[0, MaxChildren]).Select(static (name, path, children) => new FolderModel(path, name, children));

    /// <summary>Checks that a view model tree has the same names, paths and shape as a model tree.</summary>
    /// <param name="view">The view model.</param>
    /// <param name="model">The model.</param>
    /// <returns><see langword="true"/> when the trees match.</returns>
    private static bool Matches(IFolderViewModel view, FolderModel model)
    {
        List<IFolderViewModel> viewChildren = [.. view.Children];
        List<FolderModel> modelChildren = [.. model.Children];
        if (view.Name != model.Name || view.FullPath != model.FullPath || viewChildren.Count != modelChildren.Count)
        {
            return false;
        }

        for (var i = 0; i < viewChildren.Count; i++)
        {
            if (!Matches(viewChildren[i], modelChildren[i]))
            {
                return false;
            }
        }

        return true;
    }
}
