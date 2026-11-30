// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using Camelotia.Services.Models;
using Camelotia.Services.Providers;
using CsCheck;

namespace Camelotia.Tests.Services;

/// <summary>Property tests for <see cref="LocalCloud"/>.</summary>
public sealed partial class LocalCloudTests
{
    /// <summary>The longest generated file content.</summary>
    private const int MaxBytes = 64;

    /// <summary>The most steps one generated sequence holds.</summary>
    private const int MaxSteps = 12;

    /// <summary>The deepest generated folder chain.</summary>
    private const int MaxDepth = 4;

    /// <summary>The step that creates a folder.</summary>
    private const int CreateStep = 0;

    /// <summary>The step that uploads a file.</summary>
    private const int UploadStep = 1;

    /// <summary>The step that renames an entry.</summary>
    private const int RenameStep = 2;

    /// <summary>The step that deletes an entry.</summary>
    private const int DeleteStep = 3;

    /// <summary>Entry names that differ in more than case, so every file system treats them as different.</summary>
    private static readonly string[] EntryNames = ["a", "b", "c", "d.txt", "e f"];

    /// <summary>Generates one step: its kind, a name, a second name and some content.</summary>
    private static readonly Gen<(int Kind, string Name, string Other, byte[] Content)> Steps =
        Gen.Select(Gen.Int[CreateStep, DeleteStep], Gen.OneOf(EntryNames), Gen.OneOf(EntryNames), Gen.Byte.Array[0, MaxBytes]);

    /// <summary>Keeps the listing equal to a model across any run of folder, upload, rename and delete steps that the file system accepts.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Operations_KeepTheListingEqualToAModel() =>
        await Assert.That(static () => Steps.List[0, MaxSteps].SampleAsync(async static steps =>
        {
            var root = Directory.CreateTempSubdirectory("camelotia-local-model-");
            try
            {
                var cloud = new LocalCloud(new());
                Dictionary<string, (bool IsFolder, long Size)> model = [];

                foreach (var (kind, name, other, content) in steps)
                {
                    var path = Path.Combine(root.FullName, name);
                    var exists = model.TryGetValue(name, out var entry);
                    if (kind == CreateStep && !exists)
                    {
                        await cloud.CreateFolder(root.FullName, name, CancellationToken.None);
                        model[name] = (true, 0);
                    }
                    else if (kind == UploadStep && (!exists || !entry.IsFolder))
                    {
                        await using var stream = new MemoryStream(content);
                        await cloud.UploadFile(root.FullName, stream, name, CancellationToken.None);
                        model[name] = (false, content.Length);
                    }
                    else if (kind == RenameStep && exists && !model.ContainsKey(other))
                    {
                        await cloud.RenameFile(path, other, CancellationToken.None);
                        _ = model.Remove(name);
                        model[other] = entry;
                    }
                    else if (kind == DeleteStep && exists)
                    {
                        await cloud.Delete(path, entry.IsFolder, CancellationToken.None);
                        _ = model.Remove(name);
                    }
                }

                List<FileModel> files = [.. await cloud.GetFiles(root.FullName, CancellationToken.None)];

                await Assert.That(files.Count).IsEqualTo(model.Count);
                foreach (var file in files)
                {
                    await Assert.That(model.ContainsKey(file.Name)).IsTrue();
                    await Assert.That(file.IsFolder).IsEqualTo(model[file.Name].IsFolder);
                    await Assert.That(file.Size).IsEqualTo(model[file.Name].Size);
                    await Assert.That(file.Path).IsEqualTo(Path.Combine(root.FullName, file.Name));
                }
            }
            finally
            {
                root.Delete(recursive: true);
            }
        })).ThrowsNothing();

    /// <summary>Downloads exactly the bytes that were uploaded, for any size including none.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task DownloadFile_ReturnsTheUploadedBytes() =>
        await Assert.That(static () => Gen.Select(Gen.OneOf(EntryNames), Gen.Byte.Array[0, MaxBytes]).SampleAsync(async static input =>
        {
            var (name, content) = input;
            var root = Directory.CreateTempSubdirectory("camelotia-local-bytes-");
            try
            {
                var cloud = new LocalCloud(new());
                await using var upload = new MemoryStream(content);
                await cloud.UploadFile(root.FullName, upload, name, CancellationToken.None);

                await using var target = new MemoryStream();
                await cloud.DownloadFile(Path.Combine(root.FullName, name), target, CancellationToken.None);

                await Assert.That(target.ToArray()).IsEquivalentTo(content);
            }
            finally
            {
                root.Delete(recursive: true);
            }
        })).ThrowsNothing();

    /// <summary>Builds a trail that ends at the folder, chains each entry to its parent and lists the next entry among its children.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task GetBreadCrumbs_ChainsFromTheRootToTheFolder() =>
        await Assert.That(static () => Gen.OneOf(EntryNames).List[1, MaxDepth].SampleAsync(async static names =>
        {
            var root = Directory.CreateTempSubdirectory("camelotia-local-trail-");
            try
            {
                var folder = Path.Combine([root.FullName, .. names]);
                _ = Directory.CreateDirectory(folder);
                var cloud = new LocalCloud(new());

                List<FolderModel> trail = [.. await cloud.GetBreadCrumbs(folder, CancellationToken.None)];
                var missing = await cloud.GetBreadCrumbs(Path.Combine(folder, "missing"), CancellationToken.None);

                await Assert.That(trail[^1].FullPath).IsEqualTo(folder);
                await Assert.That(missing).IsEmpty();
                for (var i = 0; i < trail.Count - 1; i++)
                {
                    await Assert.That(Path.GetDirectoryName(trail[i + 1].FullPath)).IsEqualTo(trail[i].FullPath);
                    List<FolderModel> children = [.. trail[i].Children];
                    await Assert.That(children.ConvertAll(static child => child.FullPath)).Contains(trail[i + 1].FullPath);
                }
            }
            finally
            {
                root.Delete(recursive: true);
            }
        })).ThrowsNothing();

    /// <summary>Refuses to upload into a file, create a folder in a file or download a folder.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Operations_RejectTheWrongKindForAnyName() =>
        await Assert.That(static () => Gen.Select(Gen.OneOf(EntryNames), Gen.OneOf(EntryNames)).SampleAsync(async static input =>
        {
            var (fileName, otherName) = input;
            var root = Directory.CreateTempSubdirectory("camelotia-local-kind-");
            try
            {
                var cloud = new LocalCloud(new());
                var file = Path.Combine(root.FullName, fileName);
                await File.WriteAllBytesAsync(file, []);

                _ = await Assert.That(async () => await cloud.UploadFile(file, Stream.Null, otherName, CancellationToken.None)).ThrowsExactly<InvalidOperationException>();
                _ = await Assert.That(async () => await cloud.CreateFolder(file, otherName, CancellationToken.None)).ThrowsExactly<InvalidOperationException>();
                _ = await Assert.That(async () => await cloud.DownloadFile(root.FullName, Stream.Null, CancellationToken.None)).ThrowsExactly<InvalidOperationException>();
            }
            finally
            {
                root.Delete(recursive: true);
            }
        })).ThrowsNothing();

    /// <summary>Lists a drive exactly when it is ready and not optical, for every drive type and readiness.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task IsBrowsableDrive_MatchesTheRuleForEveryDriveType()
    {
        foreach (var type in Enum.GetValues<DriveType>())
        {
            foreach (var isReady in new[] { true, false })
            {
                await Assert.That(LocalCloud.IsBrowsableDrive(type, isReady)).IsEqualTo(type != DriveType.CDRom && isReady);
            }
        }
    }
}
