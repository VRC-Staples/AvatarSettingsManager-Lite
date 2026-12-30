using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace ASMLite.Tests.Editor
{
    // Scene and asset ownership for the contracts kept in the ledger-tracked test file.
    public partial class ASMLiteSmokeSetupFixtureServiceTests
    {
        private const string GeneratedRoot = "Assets/ASM-Lite";
        private AsmLiteTestContext _ctx;
        private ASMLiteSmokeSetupFixtureService _service;
        private readonly List<GameObject> _testOwnedObjects = new List<GameObject>();
        private readonly List<(string Path, string Guid)> _testOwnedAssets = new List<(string, string)>();
        private SceneSetup[] _originalScenes;
        private GlobalObjectId[] _originalSelection;
        private GlobalObjectId _originalActive;
        private Scene _fixtureScene;
        private string _scenePath;
        private string _sceneGuid;
        private string _avatarName;

        private string LegacyOwner => GeneratedRoot + "/" + _avatarName;
        private string LegacyGeneratedFolder => LegacyOwner + "/GeneratedAssets";

        [SetUp]
        public void SetUp()
        {
            // EditModeLauncher opens a fresh untitled scene for a single-scene
            // batch. Earlier tests can dirty it by creating temporary avatars.
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                var scene = SceneManager.GetSceneAt(index);
                bool runnerScene = Application.isBatchMode && SceneManager.sceneCount == 1 && string.IsNullOrEmpty(scene.path);
                Assert.That(!scene.isDirty || runnerScene, Is.True, "Save unrelated editor scenes before running fixture tests: " + scene.path);
            }
            SceneSetup[] originalScenes = EditorSceneManager.GetSceneManagerSetup();
            Assert.That(originalScenes.Length <= 1 || originalScenes.All(scene => !string.IsNullOrEmpty(scene.path)), Is.True,
                "Save the untitled scene before replacing a multi-scene setup.");
            Assert.That((File.GetAttributes(Application.dataPath) & FileAttributes.ReparsePoint) == 0, Is.True,
                "The fixture requires a regular project Assets directory.");
            foreach (var asset in Resources.FindObjectsOfTypeAll<Object>())
            {
                // Imported objects (including scripts and shaders) may be dirty
                // after compilation. SaveAssets can write native assets and importers,
                // not the imported objects themselves.
                if (asset == null || !EditorUtility.IsPersistent(asset) || !EditorUtility.IsDirty(asset)
                    || (!(asset is AssetImporter) && !AssetDatabase.IsNativeAsset(asset)))
                    continue;
                string path = AssetDatabase.GetAssetPath(asset);
                if (path.StartsWith("Packages/", System.StringComparison.Ordinal))
                {
                    // Cached registry, built-in and Git packages are immutable.
                    var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(path);
                    if (package != null && package.source != PackageSource.Local && package.source != PackageSource.Embedded)
                        continue;
                }
                else if (!path.StartsWith("Assets/", System.StringComparison.Ordinal))
                    continue;
                Assert.Fail($"Fixture creation saves assets globally. Save or discard unrelated edits to {path} ({asset.GetType().Name}).");
            }

            // The shared avatar helper writes and removes these exact folders, including suffixes.
            AssertUnusedPath(ASMLiteTestFixtures.TempDir);
            for (int suffix = 1; suffix <= 3; suffix++)
                AssertUnusedPath(ASMLiteTestFixtures.TempDir + " " + suffix);

            string id = System.Guid.NewGuid().ToString("N");
            _avatarName = "FixtureAvatar_" + id;
            _scenePath = "Assets/ASMLiteFixtureBaseline-" + id + ".unity";
            AssertUnusedPath(_scenePath);
            EnsureSharedGeneratedRoot();
            AssertUnusedPath(LegacyOwner);

            _originalScenes = originalScenes;
            _originalSelection = Selection.objects.Select(GlobalObjectId.GetGlobalObjectIdSlow).ToArray();
            _originalActive = Selection.activeObject != null ? GlobalObjectId.GetGlobalObjectIdSlow(Selection.activeObject) : default;
            try
            {
                _fixtureScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Selection.objects = new Object[0];
                Assert.That(EditorSceneManager.SaveScene(_fixtureScene, _scenePath), Is.True);
                _sceneGuid = ExistingAssetGuid(_scenePath);
                Assert.That(_sceneGuid, Is.Not.Empty);
                _ctx = ASMLiteTestFixtures.CreateTestAvatar();
                _ctx.AvatarGo.name = _avatarName;
                SaveFixtureScene();
                AssertUnusedPath(ResolveGeneratedOwner(_ctx.AvDesc));
                _service = new ASMLiteSmokeSetupFixtureService();
            }
            catch
            {
                TearDown();
                throw;
            }
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                if (OwnsFixtureScene()) _service?.Reset(out _);
                string recovery = _service?.RecoveryPath;
                if (!string.IsNullOrEmpty(recovery) && Directory.Exists(recovery))
                {
                    string archive = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(recovery)), "fixture-test-failure-evidence");
                    Directory.CreateDirectory(archive);
                    Directory.Move(recovery, Path.Combine(archive, Path.GetFileName(recovery)));
                }
            }
            finally
            {
                _service = null;
                foreach (GameObject value in _testOwnedObjects)
                    if (value != null) Object.DestroyImmediate(value);
                _testOwnedObjects.Clear();
                try
                {
                    for (int index = _testOwnedAssets.Count - 1; index >= 0; index--)
                    {
                        var asset = _testOwnedAssets[index];
                        DeleteOwnedAsset(asset.Path, asset.Guid);
                    }
                }
                finally
                {
                    _testOwnedAssets.Clear();
                    try
                    {
                        if (_ctx != null) ASMLiteTestFixtures.TearDownTestAvatar(_ctx.AvatarGo);
                    }
                    finally
                    {
                        _ctx = null;
                        if (_originalScenes != null)
                        {
                            if (_originalScenes.Length > 0 && _originalScenes.All(scene => !string.IsNullOrEmpty(scene.path)))
                                EditorSceneManager.RestoreSceneManagerSetup(_originalScenes);
                            else
                                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                            _originalScenes = null;
                            Selection.activeObject = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(_originalActive);
                            Selection.objects = _originalSelection.Select(GlobalObjectId.GlobalObjectIdentifierToObjectSlow)
                                .Where(value => value != null).ToArray();
                        }
                        DeleteOwnedAsset(_scenePath, _sceneGuid);
                        _sceneGuid = null;
                        _fixtureScene = default;
                    }
                }
            }
        }

        private bool ApplyAdmittedMutation(ASMLiteSmokeStepArgs args, string scene, string avatar, out string detail)
        {
            return ApplyAdmittedMutation(args, scene, avatar, string.Empty, out detail);
        }

        private bool ApplyAdmittedMutation(ASMLiteSmokeStepArgs args, string scene, string avatar, string evidence, out string detail)
        {
            // Explicit test preparation: production admission never saves a dirty baseline.
            AssetDatabase.SaveAssetIfDirty(_ctx.ParamsAsset);
            SaveFixtureScene();
            return _service.ApplyMutation(args, scene, avatar, evidence, out detail);
        }

        private bool OwnsFixtureScene() => !string.IsNullOrEmpty(_sceneGuid)
            && _fixtureScene.IsValid() && _fixtureScene.isLoaded && _fixtureScene.path == _scenePath
            && ExistingAssetGuid(_scenePath) == _sceneGuid;

        private void SaveFixtureScene()
        {
            Assert.That(OwnsFixtureScene() && SceneManager.GetActiveScene() == _fixtureScene, Is.True,
                "Refusing to save a scene other than the fixture's own baseline.");
            Assert.That(EditorSceneManager.SaveScene(_fixtureScene), Is.True);
        }

        private static string ResolveGeneratedOwner(VRCAvatarDescriptor avatar) =>
            Path.GetDirectoryName(ASMLite.Editor.ASMLiteGeneratedAssetMirrorService.ResolveAvatarWorkingDirectory(avatar)).Replace('\\', '/');

        private static string AbsoluteAssetPath(string path) =>
            Path.Combine(Application.dataPath, path.Substring("Assets/".Length));

        private static string ExistingAssetGuid(string path) =>
            AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets);

        private static FileAttributes? ReadAttributes(string path)
        {
            try { return File.GetAttributes(AbsoluteAssetPath(path)); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        private static void AssertUnusedPath(string path)
        {
            Assert.That(ReadAttributes(path) == null && ReadAttributes(path + ".meta") == null
                && string.IsNullOrEmpty(ExistingAssetGuid(path)), Is.True, "Refusing to use an occupied fixture path: " + path);
        }

        private static void EnsureSharedGeneratedRoot()
        {
            FileAttributes? root = ReadAttributes(GeneratedRoot);
            if (root == null)
            {
                // Establish a shared parent before capturing fixture isolation or recovery.
                // The tests own descendants, never the shared parent itself.
                CreateUnusedAssetFolder(GeneratedRoot);
                root = ReadAttributes(GeneratedRoot);
            }
            FileAttributes? meta = ReadAttributes(GeneratedRoot + ".meta");
            Assert.That(root.HasValue && (root.Value & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory
                && meta.HasValue && (meta.Value & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0
                && AssetDatabase.IsValidFolder(GeneratedRoot), Is.True, "The shared generated root or its metadata is not a regular imported folder.");
        }

        private static string CreateUnusedAssetFolder(string path)
        {
            AssertUnusedPath(path);
            string guid = AssetDatabase.CreateFolder(Path.GetDirectoryName(path).Replace('\\', '/'), Path.GetFileName(path));
            Assert.That(AssetDatabase.GUIDToAssetPath(guid), Is.EqualTo(path));
            Assert.That(AssetDatabase.IsValidFolder(path), Is.True);
            return guid;
        }

        private void CreateTestAssetFolder(string path) => _testOwnedAssets.Add((path, CreateUnusedAssetFolder(path)));

        private string TrackTestAsset(string path)
        {
            string guid = ExistingAssetGuid(path);
            Assert.That(guid, Is.Not.Empty, path);
            _testOwnedAssets.Add((path, guid));
            return guid;
        }

        private void WriteTestTextAsset(string path, string contents)
        {
            AssertUnusedPath(path);
            using (var output = new StreamWriter(new FileStream(AbsoluteAssetPath(path), FileMode.CreateNew)))
                output.Write(contents);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TrackTestAsset(path);
        }

        private static void DeleteOwnedAsset(string path, string guid)
        {
            if (string.IsNullOrEmpty(guid) || ExistingAssetGuid(path) != guid)
                return;

            var attributes = ReadAttributes(path);
            var meta = ReadAttributes(path + ".meta");
            if (!attributes.HasValue || (attributes.Value & FileAttributes.ReparsePoint) != 0
                || (meta.HasValue && (meta.Value & FileAttributes.ReparsePoint) != 0))
                return;
            if ((attributes.Value & FileAttributes.Directory) != 0 && Directory.EnumerateFileSystemEntries(AbsoluteAssetPath(path)).Any())
                return;
            Assert.That(AssetDatabase.DeleteAsset(path), Is.True, "Could not remove test-owned asset: " + path);
        }

        private static int CountSceneAvatarsNamed(string avatarName)
        {
            return Resources.FindObjectsOfTypeAll<VRCAvatarDescriptor>()
                .Count(item => item != null
                    && item.gameObject != null
                    && !EditorUtility.IsPersistent(item.gameObject)
                    && item.gameObject.scene.IsValid()
                    && item.gameObject.scene.isLoaded
                    && item.gameObject.name == avatarName);
        }
    }
}
