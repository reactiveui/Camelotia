// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using Camelotia.Presentation.AppState;
using Camelotia.Tests.Fakes;
using Camelotia.Tests.Infrastructure;
using CsCheck;
using ReactiveUI.Primitives;

namespace Camelotia.Tests.Presentation;

/// <summary>Property tests for the create folder and rename file forms.</summary>
public sealed partial class FormViewModelTests
{
    /// <summary>The message a failing operation reports.</summary>
    private const string Failure = "denied";

    /// <summary>Typed text: empty, blank, plain, padded and outside ASCII.</summary>
    private static readonly Gen<string> Texts = Gen.OneOf(string.Empty, " ", "\t", "new", " new ", "ñame", "a b");

    /// <summary>Saved browser paths: none, blank and real.</summary>
    private static readonly Gen<string> SavedPaths = Gen.OneOf(string.Empty, " ", "\t", "/", "/a", "/a b");

    /// <summary>Opens and fills the create folder form exactly when its rules allow, then closes it on success and reports a failure until it is closed.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task CreateFolder_FollowsItsRules() =>
        await Assert.That(static () => Gen.Select(Texts, SavedPaths, Gen.Bool, Gen.Bool).SampleAsync(async static input =>
        {
            var (name, savedPath, canCreate, fails) = input;
            using var cloud = new FakeCloud { InitialPath = "/", CanCreateFolder = canCreate };
            cloud.Operation = _ => fails ? Task.FromException(new IOException(Failure)) : Task.CompletedTask;
            cloud.SetAuthorized(true);
            using var browser = ViewModelBuilder.CreateCloudViewModel(new() { CurrentPath = savedPath }, cloud, new FakeFileManager());
            var form = browser.Folder;
            var path = savedPath.Length == 0 ? "/" : savedPath;
            var pathValid = !string.IsNullOrWhiteSpace(path);
            var nameValid = !string.IsNullOrWhiteSpace(name);

            await Assert.That(form.Open.CanRunNow()).IsEqualTo(pathValid && canCreate);
            await RunWhen(pathValid && canCreate, form.Open);
            form.Name = name;
            await Assert.That(form.Create.CanRunNow()).IsEqualTo(pathValid && nameValid);
            var created = pathValid && canCreate && nameValid;
            await RunWhen(created, form.Create);

            await Assert.That(cloud.Calls.Contains($"CreateFolder {path} {name}")).IsEqualTo(created);
            await Assert.That(form.HasErrorMessage).IsEqualTo(created && fails);
            await Assert.That(!created || !fails || form.ErrorMessage == Failure).IsTrue();
            await Assert.That(!created || fails || (!form.IsVisible && form.Name.Length == 0)).IsTrue();

            await RunWhen(form.IsVisible, form.Close);
            await Assert.That(form.HasErrorMessage).IsFalse();
        })).ThrowsNothing();

    /// <summary>Opens the rename form only for a selection with a name, sends the selected path and new name, and clears the new name when it closes.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task RenameFile_FollowsItsRules() =>
        await Assert.That(static () => Gen.Select(Texts, Texts).SampleAsync(async static input =>
        {
            var (selectedName, newName) = input;
            using var cloud = new FakeCloud { InitialPath = "/" };
            cloud.Files = _ => [new() { Name = selectedName, Path = "/entry" }];
            cloud.SetAuthorized(true);
            using var browser = ViewModelBuilder.CreateCloudViewModel(new(), cloud, new FakeFileManager());
            var form = browser.Rename;
            await browser.Refresh.RunAsync(RxVoid.Default);
            var selectedValid = !string.IsNullOrWhiteSpace(selectedName);
            var newValid = !string.IsNullOrWhiteSpace(newName);

            await Assert.That(form.Open.CanRunNow()).IsFalse();
            foreach (var file in browser.Files)
            {
                browser.SelectedFile = file;
            }

            await Assert.That(form.Open.CanRunNow()).IsEqualTo(selectedValid);
            await RunWhen(selectedValid, form.Open);
            form.NewName = newName;
            await Assert.That(form.Rename.CanRunNow()).IsEqualTo(selectedValid && newValid);
            await RunWhen(selectedValid && newValid, form.Rename);

            await Assert.That(cloud.Calls.Contains($"RenameFile /entry {newName}")).IsEqualTo(selectedValid && newValid);
            await Assert.That(!selectedValid || !newValid || (!form.IsVisible && form.NewName.Length == 0)).IsTrue();
        })).ThrowsNothing();

    /// <summary>Starts from the saved form text and saves every value typed afterwards.</summary>
    /// <returns>A task that completes when the test finishes.</returns>
    [Test]
    public async Task Forms_StartFromAndSaveEveryTypedValue() =>
        await Assert.That(static () => Gen.Select(Texts, Texts, Texts, Texts).SampleAsync(async static input =>
        {
            var (savedFolder, savedRename, typedFolder, typedRename) = input;
            using var cloud = new FakeCloud { InitialPath = "/" };
            cloud.SetAuthorized(true);
            var state = new CloudState();
            state.CreateFolderState.Name = savedFolder;
            state.RenameFileState.NewName = savedRename;
            using var browser = ViewModelBuilder.CreateCloudViewModel(state, cloud, new FakeFileManager());

            await Assert.That((browser.Folder.Name, browser.Rename.NewName)).IsEqualTo((savedFolder, savedRename));

            browser.Folder.Name = typedFolder;
            browser.Rename.NewName = typedRename;

            await Assert.That((state.CreateFolderState.Name, state.RenameFileState.NewName)).IsEqualTo((typedFolder, typedRename));
        })).ThrowsNothing();

    /// <summary>Runs a command only when it is expected to be allowed.</summary>
    /// <param name="run">Whether to run the command.</param>
    /// <param name="command">The command.</param>
    /// <returns>A task that completes when the command finishes, or at once when it is not run.</returns>
    private static Task RunWhen(bool run, ReactiveUI.ReactiveCommand<RxVoid, RxVoid> command) => run ? command.RunAsync(RxVoid.Default) : Task.CompletedTask;
}
