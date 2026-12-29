using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ASMLite.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

namespace ASMLite.Tests.Editor
{
    // The fixture service owns both pre-mutation capture and live restoration.
    internal sealed partial class ASMLiteSmokeSetupFixtureService
    {
        private FixtureBaseline _baseline;
        private bool _recoveryFailed;
        internal Action BeforeProofPublicationForTesting;
        internal Action<string> RecoveryPhaseForTesting;
        internal string RecoveryPath => _baseline == null ? string.Empty : _baseline.directory;

        private sealed class CreatedComponentTree
        {
            internal VRCAvatarDescriptor Avatar;
            internal GameObject Root;
            internal Scene Scene;
            internal HashSet<Object> Members;
        }

        private readonly List<CreatedComponentTree> _createdComponentTrees = new List<CreatedComponentTree>();

        private void CaptureBeforeMutation(string mutation, string avatarName, VRCAvatarDescriptor graphAvatar = null)
        {
            ConsumeExplicitClearance();
            if (_recoveryFailed) throw new InvalidOperationException("Fixture recovery is blocked; repair and explicitly verify the retained baseline.");
            if (_baseline == null && !CheckRecoveryAdmission(out string admission))
                throw new InvalidOperationException(admission);
            bool first = _baseline == null;
            FixtureBaseline next = first ? new FixtureBaseline() : JsonUtility.FromJson<FixtureBaseline>(JsonUtility.ToJson(_baseline));
            if (first)
            {
                next.directory = Path.Combine(RecoveryRoot, Guid.NewGuid().ToString("N"));
                next.scenes = EditorSceneManager.GetSceneManagerSetup();
                if (next.scenes.Length == 0 || next.scenes.Any(scene => string.IsNullOrEmpty(scene.path)))
                    throw new InvalidOperationException("Fixture baseline requires saved, restart-resolvable scene setup.");
                next.selection = Selection.objects.Select(DurableId).ToArray();
                next.active = DurableId(Selection.activeObject);
            }
            VRCAvatarDescriptor avatar = graphAvatar != null ? graphAvatar : FindSceneAvatarByName(avatarName, true);
            bool generated = mutation == ASMLiteSmokeSetupFixtureMutationIds.StaleGeneratedFolder
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.MissingGeneratedFolder
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.VendorizedStateBaseline
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.StaleVendorizedReferences
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.GeneratedFolderWithoutComponent
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.ControlledCorruptGeneratedAsset;
            bool component = mutation == ASMLiteSmokeSetupFixtureMutationIds.RemoveComponent
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.CleanAddBaseline
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.ExistingComponentBaseline
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.VendorizedStateBaseline
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.StaleVendorizedReferences
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.DetachedStateBaseline
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.GeneratedFolderWithoutComponent;
            if (component && avatar != null && !first)
                RequireRecoverableComponentTrees();
            if (avatar != null && (generated || component))
                CaptureOwnedGeneratedGraph(next, avatar);
            if (generated)
            {
                if (string.IsNullOrWhiteSpace(avatarName) || avatarName.IndexOfAny(new[] { '/', '\\', ':', '\0' }) >= 0
                    || avatarName == "." || avatarName == "..")
                    throw new InvalidOperationException("Invalid generated-fixture avatar path segment.");
                CaptureFile(next, GeneratedRoot + "/" + avatarName + "/GeneratedAssets");
                CaptureFile(next, GeneratedRoot + "/" + avatarName + "/GeneratedAssets.meta");
                CaptureParent(next, GeneratedRoot + "/" + avatarName);
                CaptureParent(next, GeneratedRoot);
            }
            if (avatar != null && mutation == ASMLiteSmokeSetupFixtureMutationIds.CleanAddBaseline)
                RequireGeneratedReferencesCovered(next, avatar);
            if (component && avatar != null)
            {
                CaptureScene(next, avatar.gameObject.scene);
                ASMLiteComponent original = avatar.GetComponentInChildren<ASMLiteComponent>(true);
                string avatarId = DurableId(avatar);
                if (original == null)
                {
                    if (!next.absentComponents.Contains(avatarId) && !next.trees.Any(tree => tree.avatar == avatarId))
                        next.absentComponents.Add(avatarId);
                }
                else if (!next.absentComponents.Contains(avatarId) && !next.trees.Any(tree => tree.avatar == avatarId))
                {
                    GameObject root = original.gameObject;
                    if (root == avatar.gameObject || PrefabUtility.IsPartOfPrefabInstance(root))
                        throw new InvalidOperationException("Fixture subtree recovery requires a non-prefab child hierarchy.");
                    string[] members = HierarchyObjects(root).Select(DurableId).ToArray();
                    foreach (Object value in HierarchyObjects(root)) CaptureObject(next, value);
                    next.trees.Add(new CoveredTree
                    {
                        root = DurableId(root), parent = DurableId(root.transform.parent), avatar = avatarId,
                        scene = root.scene.path, sibling = root.transform.GetSiblingIndex(), members = members,
                        stage = "Assets/ASMLiteFixtureStage-" + Guid.NewGuid().ToString("N") + ".unity",
                        stageGuid = Guid.NewGuid().ToString("N")
                    });
                    // Capture only inbound properties that point into the covered subtree.
                    foreach (Object owner in LoadedSceneObjects())
                        if (!members.Contains(DurableId(owner)))
                        {
                            ReferenceValue[] refs = ReferenceValues(owner);
                            ReferenceValue[] inbound = refs.Where(reference => members.Contains(reference.target)).ToArray();
                            if (inbound.Length > 0) CaptureReferencesOnly(next, owner, inbound);
                        }
                }
            }
            if (avatar != null && (mutation == ASMLiteSmokeSetupFixtureMutationIds.SelectedInactiveAvatar
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.UnselectedInactiveAvatar))
            {
                CaptureScene(next, avatar.gameObject.scene);
                string id = DurableId(avatar.gameObject);
                if (!next.properties.Any(property => property.id == id && property.path == "m_IsActive"))
                    next.properties.Add(new CoveredProperty { id = id, path = "m_IsActive", value = avatar.gameObject.activeSelf });
            }
            if (avatar != null && (mutation == ASMLiteSmokeSetupFixtureMutationIds.CleanAddBaseline
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.StaleVendorizedReferences))
            {
                CaptureScene(next, avatar.gameObject.scene);
                CaptureObject(next, avatar);
                if (mutation == ASMLiteSmokeSetupFixtureMutationIds.CleanAddBaseline
                    && !next.pipelines.Any(item => item.avatar == DurableId(avatar)))
                    next.pipelines.Add(new CoveredPipeline { avatar = DurableId(avatar),
                        component = DurableId(avatar.GetComponent<VRC.Core.PipelineManager>()) });
            }
            if (avatar != null && (mutation == ASMLiteSmokeSetupFixtureMutationIds.CleanAddBaseline
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.DetachedStateBaseline))
            {
                CaptureAsset(next, avatar.expressionParameters);
                if (mutation == ASMLiteSmokeSetupFixtureMutationIds.CleanAddBaseline)
                {
                    CaptureAsset(next, avatar.expressionsMenu);
                    foreach (var layer in avatar.baseAnimationLayers ?? Array.Empty<VRCAvatarDescriptor.CustomAnimLayer>())
                        if (layer.type == VRCAvatarDescriptor.AnimLayerType.FX) CaptureAsset(next, layer.animatorController);
                    // The existing cleanup API saves assets globally. Refuse rather than save operator edits.
                    // Imported shader dirty flags describe compiler state, not saveable shader source.
                    foreach (Object asset in Resources.FindObjectsOfTypeAll<Object>())
                        if (asset != null && EditorUtility.IsPersistent(asset) && EditorUtility.IsDirty(asset)
                            && !(asset is Shader && !AssetDatabase.IsNativeAsset(asset))
                            && AssetDatabase.GetAssetPath(asset).StartsWith("Assets/", StringComparison.Ordinal)
                            && !CoversFile(next, AssetDatabase.GetAssetPath(asset)))
                            throw new InvalidOperationException("Cleanup would save an unrelated dirty asset: " + AssetDatabase.GetAssetPath(asset));
                }
            }
            if (mutation == ASMLiteSmokeSetupFixtureMutationIds.TempSceneSetupRestore)
            {
                RequireSafeSceneReplacement();
                next.ownedScenes.Add("exclusively-fixture-owned-unsaved-" + Guid.NewGuid().ToString("N"));
            }
            // Mutations that create scene objects still require an admitted active scene.
            if (mutation == ASMLiteSmokeSetupFixtureMutationIds.DuplicateAvatarName
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.SelectedDuplicateAvatar
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.WrongObjectSelection
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.WrongAvatarSelection
                || mutation == ASMLiteSmokeSetupFixtureMutationIds.SameNameNonAvatar)
                CaptureScene(next, SceneManager.GetActiveScene());
            if (first)
                foreach (Object value in LoadedSceneObjects())
                    next.ambient.Add(new AmbientObject { id = DurableId(value), scene = SceneOf(value).path, json = CanonicalJson(value) });
            if (generated || mutation == ASMLiteSmokeSetupFixtureMutationIds.CleanAddBaseline)
                foreach (Object asset in Resources.FindObjectsOfTypeAll<Object>())
                    if (asset != null && EditorUtility.IsPersistent(asset) && EditorUtility.IsDirty(asset)
                        && !(asset is Shader && !AssetDatabase.IsNativeAsset(asset))
                        && AssetDatabase.GetAssetPath(asset).StartsWith("Assets/", StringComparison.Ordinal)
                        && !CoversFile(next, AssetDatabase.GetAssetPath(asset)))
                        throw new InvalidOperationException("Fixture mutation would save an unrelated dirty asset.");
            // Admission and captures precede directory publication. Any interrupted preparation
            // after directory creation is deliberately visible as invalid, never implicitly cleared.
            Directory.CreateDirectory(next.directory);
            foreach (SceneCopy copy in next.copies)
            {
                CopyVerified(ToAbsoluteProjectPath(copy.scene), Path.Combine(next.directory, copy.copy), copy.hash);
                CopyVerified(ToAbsoluteProjectPath(copy.scene + ".meta"), Path.Combine(next.directory, copy.metaCopy), copy.metaHash);
            }
            foreach (CoveredFile file in next.files) PrepareFileCopy(next, file);
            int revision = Directory.GetFiles(next.directory, "baseline-*.json").Length;
            string manifest = Path.Combine(next.directory, "baseline-" + revision.ToString("D4") + ".json");
            DurableWrite(manifest, JsonUtility.ToJson(next, true));
            DurableWrite(Path.Combine(next.directory, "pending-" + revision.ToString("D4") + ".json"), FileHash(manifest));
            _baseline = next;
            foreach (Object value in LoadedSceneObjects()) Remember(value);
            foreach (Object value in Selection.objects) Remember(value);
            Remember(Selection.activeObject);
            ValidateRecoveryCopies(next);
            DurableWrite(Path.Combine(next.directory, "capture-correspondence-" + revision.ToString("D4") + ".json"),
                JsonUtility.ToJson(CreateMapping(true), true));
        }

        private static void RequireGeneratedReferencesCovered(FixtureBaseline baseline, VRCAvatarDescriptor avatar)
        {
            if (ASMLiteGeneratedOwnershipPolicy.HasDescriptorGeneratedReferencesUnderPrefix(avatar, GeneratedRoot,
                path => !CoversFile(baseline, path)))
                throw new InvalidOperationException("Generated graph ownership does not cover a foreign descriptor reference.");
            var component = avatar.GetComponentInChildren<ASMLiteComponent>(true);
            if (component != null && component.useVendorizedGeneratedAssets
                && !CoversFile(baseline, ASMLiteGeneratedOwnershipPolicy.NormalizeAssetPath(component.vendorizedGeneratedAssetsPath)))
                throw new InvalidOperationException("Generated graph ownership does not cover the component's vendorized path.");
        }

        private static string OwnedGeneratedGraphRoot(VRCAvatarDescriptor avatar, bool requirePayload = true)
        {
            string working = ASMLiteGeneratedAssetMirrorService.ResolveAvatarWorkingDirectory(avatar);
            string owner = SafeAssetPath(Path.GetDirectoryName(working).Replace('\\', '/'));
            string generated = owner + "/GeneratedAssets";
            if (Directory.Exists(ToAbsoluteProjectPath(owner)))
            {
                foreach (string member in Directory.EnumerateFileSystemEntries(ToAbsoluteProjectPath(owner)))
                {
                    string name = Path.GetFileName(member);
                    if (name != "WorkingAssets" && name != "WorkingAssets.meta" && name != "GeneratedAssets" && name != "GeneratedAssets.meta")
                        throw new InvalidOperationException("Generated graph ownership does not cover owner member: " + name);
                }
                foreach (string entry in DirectoryEntries(ToAbsoluteProjectPath(owner)))
                {
                    if (entry == "WorkingAssets/" || entry == "GeneratedAssets/" || entry == "WorkingAssets.meta" || entry == "GeneratedAssets.meta") continue;
                    string[] parts = entry.Split('/');
                    string name = parts.Last();
                    if (name.EndsWith(".meta", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 5);
                    if (parts.Length != 2 || (parts[0] != "WorkingAssets" && parts[0] != "GeneratedAssets")
                        || !Regex.IsMatch(name, @"\AASMLite_(FX\.controller|Params\.asset|Menu\.asset|Presets_Menu\.asset|Slot[1-8]_(Menu|ConfirmMenu|ResetConfirmMenu)\.asset)\z"))
                        throw new InvalidOperationException("Generated graph ownership does not cover graph member: " + entry);
                }
                if (requirePayload && Directory.Exists(ToAbsoluteProjectPath(working)) && !ASMLiteGeneratedAssetMirrorService.IsOwnedWorkingFolder(avatar, working))
                    throw new InvalidOperationException("Working graph ownership could not be verified.");
                if (requirePayload && Directory.Exists(ToAbsoluteProjectPath(generated)) && !ASMLiteGeneratedAssetMirrorService.ValidateVendorizedFolderForDelete(avatar, generated).Success)
                    throw new InvalidOperationException("Generated graph ownership could not be verified.");
            }
            return owner;
        }

        private static void CaptureOwnedGeneratedGraph(FixtureBaseline baseline, VRCAvatarDescriptor avatar)
        {
            // Cover only this independently resolved owner, including both graphs, staging
            // siblings and prior absence. Other avatar directories are never captured.
            string owner = OwnedGeneratedGraphRoot(avatar);
            CaptureFile(baseline, owner);
            CaptureFile(baseline, owner + ".meta");
            CaptureParent(baseline, GeneratedRoot);
        }

        private void CaptureScene(FixtureBaseline baseline, Scene scene)
        {
            if (baseline.copies.Any(copy => copy.scene == scene.path)) return;
            if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrEmpty(scene.path) || scene.isDirty)
                throw new InvalidOperationException("Covered scene must be saved and clean before fixture mutation.");
            string suffix = baseline.copies.Count.ToString("D4");
            baseline.copies.Add(new SceneCopy { scene = scene.path, guid = AssetDatabase.AssetPathToGUID(scene.path),
                copy = "scene-" + suffix + ".unity", metaCopy = "scene-" + suffix + ".unity.meta",
                hash = FileHash(ToAbsoluteProjectPath(scene.path)), metaHash = FileHash(ToAbsoluteProjectPath(scene.path + ".meta")) });
        }

        private void CaptureObject(FixtureBaseline baseline, Object value)
        {
            string id = DurableId(value);
            CoveredObject existing = baseline.objects.FirstOrDefault(item => item.id == id);
            if (existing != null && !string.IsNullOrEmpty(existing.json)) return;
            if (existing != null) throw new InvalidOperationException("Later coverage cannot replace the first reference-only baseline.");
            if (PrefabUtility.IsPartOfPrefabInstance(value)) throw new InvalidOperationException("Prefab fixture state is not admitted by this recovery route.");
            baseline.objects.Add(new CoveredObject { id = id, type = value.GetType().AssemblyQualifiedName,
                json = CanonicalJson(value), rawJson = EditorJsonUtility.ToJson(value), references = ReferenceValues(value) });
            Remember(value);
        }

        private void CaptureReferencesOnly(FixtureBaseline baseline, Object owner, ReferenceValue[] inbound)
        {
            string id = DurableId(owner);
            CoveredObject existing = baseline.objects.FirstOrDefault(item => item.id == id);
            if (existing != null)
            {
                existing.references = existing.references.Concat(inbound.Where(value => !existing.references.Any(old => old.path == value.path))).ToArray();
                return;
            }
            baseline.objects.Add(new CoveredObject { id = id, type = owner.GetType().AssemblyQualifiedName,
                json = string.Empty, rawJson = string.Empty, references = inbound });
            Remember(owner);
        }

        private void CaptureAsset(FixtureBaseline baseline, Object asset)
        {
            if (asset == null) return;
            string path = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("Covered assets must be saved.");
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath(path);
            if (assets.Length > 0 && assets.All(value => baseline.objects.Any(item => item.id == DurableId(value) && !string.IsNullOrEmpty(item.json)))) return;
            foreach (Object value in assets)
                if (EditorUtility.IsDirty(value)) throw new InvalidOperationException("Covered asset must be clean: " + path);
            CaptureFile(baseline, path);
            CaptureFile(baseline, path + ".meta");
            foreach (Object value in assets) CaptureObject(baseline, value);
        }

        private static void CaptureParent(FixtureBaseline baseline, string path)
        {
            // Existing parent contents and metadata are not owned by the fixture.
            bool existing = Directory.Exists(ToAbsoluteProjectPath(path));
            if (!existing && !baseline.files.Any(file => file.path == path))
                baseline.files.Add(new CoveredFile { path = SafeAssetPath(path), directory = true, exists = false,
                    parentOnly = true, copy = "file-" + baseline.files.Count.ToString("D4"), entries = Array.Empty<string>() });
            CaptureFile(baseline, path + ".meta", compareOnly: existing);
        }

        private static bool CoversFile(FixtureBaseline baseline, string path)
            => baseline.files.Any(file => file.path == path || (file.directory && !file.parentOnly && path.StartsWith(file.path + "/", StringComparison.Ordinal)));

        private static void CaptureFile(FixtureBaseline baseline, string path, bool compareOnly = false)
        {
            path = SafeAssetPath(path);
            if (CoversFile(baseline, path)) return;
            if (baseline.files.Any(file => file.path.StartsWith(path + "/", StringComparison.Ordinal)))
                throw new InvalidOperationException("Later coverage would replace an earlier file baseline.");
            string absolute = ToAbsoluteProjectPath(path);
            RejectReparse(absolute);
            bool directory = Directory.Exists(absolute) || (!File.Exists(absolute) && !Path.HasExtension(path));
            baseline.files.Add(new CoveredFile { path = path, directory = directory, compareOnly = compareOnly,
                exists = directory ? Directory.Exists(absolute) : File.Exists(absolute),
                copy = "file-" + baseline.files.Count.ToString("D4"),
                hash = directory ? DirectoryHash(absolute) : (File.Exists(absolute) ? FileHash(absolute) : string.Empty),
                entries = directory && Directory.Exists(absolute) ? DirectoryEntries(absolute) : Array.Empty<string>() });
        }

        private void ConsumeExplicitClearance()
        {
            if (_baseline == null || !File.Exists(Path.Combine(_baseline.directory, "verified.json"))) return;
            if (!CheckRecoveryAdmission(out string detail)) throw new InvalidOperationException(detail);
            _baseline = null;
            _recoveryFailed = false;
            _cleanupLedger.Clear();
            _live.Clear(); _reverse.Clear(); _ownedObjects.Clear(); _createdComponentTrees.Clear();
            HasCleanResetProof = true;
        }

        private bool RestoreAndVerify(out string detail)
        {
            Object[] suspendedSelection = null;
            Object suspendedActive = null;
            try
            {
                ConsumeExplicitClearance();
                if (_baseline == null)
                {
                    if (!CheckRecoveryAdmission(out detail)) { HasCleanResetProof = false; return false; }
                    HasCleanResetProof = true;
                    detail = "No pending fixture baseline; no restoration was performed.";
                    return true;
                }
                if (_recoveryFailed) throw new InvalidOperationException("Fixture reset is latched after failure. Manual repair and explicit verification are required.");
                ValidateRecoveryCopies(_baseline);
                RequireSharedFixtureParents();
                RequireRecoverableComponentTrees();
                var initiallyDirty = new HashSet<string>(_baseline.copies
                    .Where(copy => SceneManager.GetSceneByPath(copy.scene).isDirty).Select(copy => copy.scene));
                if (_baseline.pipelines.Any(item => string.IsNullOrEmpty(item.component)))
                {
                    suspendedSelection = Selection.objects;
                    suspendedActive = Selection.activeObject;
                    SuspendRecoverySelection();
                }
                RestorePipelineAbsence();
                RecoveryPhaseForTesting?.Invoke("pipeline-restored");
                RequireRecoverableComponentTrees();
                foreach (CreatedComponentTree created in _createdComponentTrees)
                {
                    RequireUnchangedCreatedComponentTree(created);
                    if (created.Root != null) Object.DestroyImmediate(created.Root);
                }
                foreach (CoveredTree tree in _baseline.trees)
                {
                    RequireKnownComponentTrees(ResolveCaptured(tree.avatar) as VRCAvatarDescriptor, tree);
                    if (CoveredTreeMissing(tree)) RestoreTree(tree);
                }
                foreach (CoveredObject item in _baseline.objects)
                {
                    if (string.IsNullOrEmpty(item.rawJson)) continue;
                    Object target = ResolveCaptured(item.id);
                    if (target == null || target.GetType().AssemblyQualifiedName != item.type) throw new InvalidOperationException("Covered object correspondence is missing: " + item.id);
                    EditorJsonUtility.FromJsonOverwrite(item.rawJson, target);
                }
                foreach (CoveredProperty item in _baseline.properties)
                {
                    Object target = ResolveCaptured(item.id);
                    if (target == null) throw new InvalidOperationException("Covered property owner is missing.");
                    var serialized = new SerializedObject(target);
                    var property = serialized.FindProperty(item.path);
                    if (property == null) throw new InvalidOperationException("Covered property is missing.");
                    property.boolValue = item.value;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                foreach (CoveredTree tree in _baseline.trees)
                {
                    var root = (GameObject)ResolveCaptured(tree.root);
                    var parent = ResolveCaptured(tree.parent) as Transform;
                    if (parent == null) throw new InvalidOperationException("Covered subtree parent correspondence is missing.");
                    root.transform.SetParent(parent, false);
                    root.transform.SetSiblingIndex(tree.sibling);
                }
                RestoreFiles();
                RemapReferences();
                while (_cleanupLedger.Count > 0)
                {
                    CleanupEntry entry = _cleanupLedger.Pop();
                    entry.Cleanup?.Invoke();
                }
                // Cleanup entries can restore the action's avatar selection. Drain that
                // inspector lifetime too, before native save/import callbacks can rebuild it.
                if (suspendedSelection != null) SuspendRecoverySelection();
                PublishCorrespondenceAndSave(initiallyDirty);
                RestoreSceneSetupAndSelection();
                if (suspendedSelection != null) ActiveEditorTracker.sharedTracker.ForceRebuild();
                RecoveryPhaseForTesting?.Invoke("selection-restored");
                if (!CompareBaseline(out detail)) throw new InvalidOperationException(detail);
                BeforeProofPublicationForTesting?.Invoke();
                PublishClearance(_baseline);
                HasCleanResetProof = true;
                _baseline = null;
                _live.Clear(); _reverse.Clear(); _ownedObjects.Clear(); _createdComponentTrees.Clear();
                detail = "Setup fixture reset completed with captured baseline proof.";
                return true;
            }
            catch (Exception ex)
            {
                _recoveryFailed = true;
                HasCleanResetProof = false;
                detail = "SETUP_FIXTURE_RECOVERY_BLOCKED: " + ex.Message + " Recovery: " + RecoveryPath;
                return false;
            }
            finally
            {
                if (suspendedSelection != null && !HasCleanResetProof)
                {
                    Selection.activeObject = suspendedActive;
                    Selection.objects = suspendedSelection.Where(value => value != null).ToArray();
                }
            }
        }

        private void RequireSharedFixtureParents()
        {
            // A comparison-only .meta entry also records that its directory existed.
            foreach (CoveredFile file in _baseline.files)
            {
                if (!file.compareOnly) continue;
                string path = ToAbsoluteProjectPath(file.path);
                string parent = Path.ChangeExtension(path, null);
                RejectReparse(parent);
                RejectReparse(path);
                if (!Directory.Exists(parent) || Directory.Exists(path)
                    || File.Exists(path) != file.exists || (file.exists && FileHash(path) != file.hash))
                    throw new InvalidOperationException("Shared fixture parent or metadata changed: " + file.path);
            }
        }

        private void RequireRecoverableComponentTrees()
        {
            foreach (CreatedComponentTree created in _createdComponentTrees)
                RequireUnchangedCreatedComponentTree(created);
            foreach (string avatarId in _baseline.absentComponents)
                RequireKnownComponentTrees(ResolveCaptured(avatarId) as VRCAvatarDescriptor, null);
            foreach (CoveredTree tree in _baseline.trees)
            {
                RequireKnownComponentTrees(ResolveCaptured(tree.avatar) as VRCAvatarDescriptor, tree);
                CoveredTreeMissing(tree);
            }
        }

        private void RequireKnownComponentTrees(VRCAvatarDescriptor avatar, CoveredTree tree)
        {
            if (avatar == null) throw new InvalidOperationException("Covered avatar correspondence is missing.");
            foreach (ASMLiteComponent component in avatar.GetComponentsInChildren<ASMLiteComponent>(true))
            {
                if (_createdComponentTrees.Any(created => ReferenceEquals(created.Avatar, avatar) && created.Members.Contains(component)))
                    continue;
                if (tree != null && (tree.members.Any(id => ReferenceEquals(ResolveCaptured(id), component))
                    || _baseline.ambient.Any(item => ReferenceEquals(ResolveCaptured(item.id), component))))
                    continue;
                throw new InvalidOperationException("Cleanup would delete or displace an ASM-Lite object not created by the fixture: " + component.name);
            }
        }

        private bool CoveredTreeMissing(CoveredTree tree)
        {
            var avatar = ResolveCaptured(tree.avatar) as VRCAvatarDescriptor;
            var parent = ResolveCaptured(tree.parent) as Transform;
            if (avatar == null || parent == null || !parent.gameObject.scene.isLoaded || parent.gameObject.scene.path != tree.scene
                || (parent != avatar.transform && !parent.IsChildOf(avatar.transform)))
                throw new InvalidOperationException("Covered subtree parent or scene correspondence is missing.");
            var root = ResolveCaptured(tree.root) as GameObject;
            var members = new HashSet<Object>(SceneObjectReferenceComparer.Instance);
            foreach (string id in tree.members)
            {
                Object member = ResolveCaptured(id);
                if (member != null) members.Add(member);
            }
            if (root == null && members.Count == 0) return true;
            if (root != null && root.scene == parent.gameObject.scene && ReferenceEquals(root.transform.parent, parent)
                && members.Count == tree.members.Length && members.SetEquals(HierarchyObjects(root)))
                return false;
            throw new InvalidOperationException("Covered ASM-Lite hierarchy partially missing, moved, or changed membership; refusing to replace it.");
        }

        private void RemoveFixtureComponentTree(VRCAvatarDescriptor avatar, ASMLiteComponent component)
        {
            if (component == null) return;
            // Fixture mutations may intentionally remove the exact admitted original or an
            // earlier recorded creation. The recovery path never destroys a covered original.
            RequireRecoverableComponentTrees();
            GameObject root = component.gameObject;
            string avatarId = DurableId(avatar);
            if (!_baseline.trees.Any(tree => tree.avatar == avatarId && ReferenceEquals(ResolveCaptured(tree.root), root))
                && !_createdComponentTrees.Any(created => ReferenceEquals(created.Avatar, avatar) && ReferenceEquals(created.Root, root)))
                throw new InvalidOperationException("Fixture mutation would remove an unrecorded ASM-Lite hierarchy.");
            Object.DestroyImmediate(root);
        }

        private static void RequireUnchangedCreatedComponentTree(CreatedComponentTree created)
        {
            // A deleted fixture root is harmless only if none of its members were moved out.
            if (created.Root == null)
            {
                if (created.Members.All(member => member == null)) return;
            }
            else if (created.Avatar != null && ReferenceEquals(created.Root.transform.parent, created.Avatar.transform)
                && created.Root.scene == created.Scene && created.Members.SetEquals(HierarchyObjects(created.Root)))
            {
                return;
            }
            throw new InvalidOperationException("Fixture-created ASM-Lite hierarchy moved or changed membership; refusing to delete it.");
        }

        private void SuspendRecoverySelection()
        {
            // A selected descriptor's stock SDK OnEnable recreates an absent pipeline
            // when Unity rebuilds its inspector. Quiesce only selection, never inspector locks.
            Selection.objects = Array.Empty<Object>();
            ActiveEditorTracker.sharedTracker.ForceRebuild();
            var avatars = new HashSet<Object>(_baseline.pipelines.Where(item => string.IsNullOrEmpty(item.component))
                .Select(item => ResolveCaptured(item.avatar)));
            if (Resources.FindObjectsOfTypeAll<UnityEditor.Editor>().Any(editor => editor != null && editor.targets.Any(avatars.Contains)))
                throw new InvalidOperationException("Close the inspector for an absent-pipeline fixture avatar before reset; its editor lifetime is not controlled by selection.");
        }

        private void RestorePipelineAbsence()
        {
            foreach (CoveredPipeline item in _baseline.pipelines.Where(item => string.IsNullOrEmpty(item.component)))
            {
                var avatar = ResolveCaptured(item.avatar) as VRCAvatarDescriptor;
                if (avatar == null) throw new InvalidOperationException("Covered avatar correspondence is missing.");
                var pipeline = avatar.GetComponent<VRC.Core.PipelineManager>();
                if (pipeline == null) continue;
                // Selecting the avatar after real Add opens the stock SDK inspector, which
                // adds this component. Only its pristine default is admitted, never upload data.
                Scene preview = EditorSceneManager.NewPreviewScene();
                try
                {
                    var probe = new GameObject("ASM-Lite pipeline default");
                    SceneManager.MoveGameObjectToScene(probe, preview);
                    var pristine = probe.AddComponent<VRC.Core.PipelineManager>();
                    if (EditorJsonUtility.ToJson(pipeline) != EditorJsonUtility.ToJson(pristine))
                        throw new InvalidOperationException("Cleanup would delete unrelated pipeline data on the covered avatar.");
                    Object.DestroyImmediate(pipeline);
                }
                finally { EditorSceneManager.ClosePreviewScene(preview); }
            }
        }

        private void RestoreTree(CoveredTree tree)
        {
            // Only normal cleanup in the original process reaches this. Startup and manual
            // comparison never reconstruct objects or infer identity from reused original IDs.
            SceneCopy copy = _baseline.copies.Single(value => value.scene == tree.scene);
            string stage = ToAbsoluteProjectPath(tree.stage);
            if (File.Exists(stage) || File.Exists(stage + ".meta")) throw new InvalidOperationException("Recorded staging path is already present.");
            CopyVerified(Path.Combine(_baseline.directory, copy.copy), stage, copy.hash);
            string meta = File.ReadAllText(Path.Combine(_baseline.directory, copy.metaCopy));
            string line = "guid: " + copy.guid;
            if (meta.Split('\n').Count(value => value.Trim() == line) != 1) throw new InvalidDataException("Scene snapshot metadata GUID mismatch.");
            DurableWrite(stage + ".meta", meta.Replace(line, "guid: " + tree.stageGuid));
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Scene staging = EditorSceneManager.OpenScene(tree.stage, OpenSceneMode.Additive);
            var replacements = new Dictionary<string, Object>();
            foreach (string original in tree.members)
            {
                Object value = ResolveId(SnapshotIdentity(original, copy.guid, tree.stageGuid));
                CoveredObject captured = _baseline.objects.Single(item => item.id == original);
                if (value == null || value.GetType().AssemblyQualifiedName != captured.type) throw new InvalidDataException("Native snapshot correspondence is unverifiable.");
                replacements.Add(original, value);
            }
            var root = replacements[tree.root] as GameObject;
            if (root == null || !new HashSet<Object>(HierarchyObjects(root)).SetEquals(replacements.Values))
                throw new InvalidDataException("Native snapshot subtree object set does not match capture.");
            // Scene import/open callbacks run above; never replace a surviving original
            // or displace a newly added, unrecorded substitute.
            RequireKnownComponentTrees(ResolveCaptured(tree.avatar) as VRCAvatarDescriptor, tree);
            if (!CoveredTreeMissing(tree)) throw new InvalidOperationException("Covered ASM-Lite hierarchy reappeared during recovery.");
            root.transform.SetParent(null, false);
            SceneManager.MoveGameObjectToScene(root, SceneManager.GetSceneByPath(tree.scene));
            foreach (var pair in replacements) _live[pair.Key] = pair.Value;
            // Staging is exclusively fixture-owned. Its remaining scene objects are never
            // part of the target; close it without importing them into the covered footprint.
            EditorSceneManager.CloseScene(staging, true);
        }

        private void RemapReferences()
        {
            foreach (CoveredObject item in _baseline.objects)
            {
                Object owner = ResolveCaptured(item.id);
                if (owner == null) throw new InvalidOperationException("Reference owner is missing: " + item.id);
                var serialized = new SerializedObject(owner);
                foreach (ReferenceValue reference in item.references)
                {
                    var property = serialized.FindProperty(reference.path);
                    if (property == null || property.propertyType != SerializedPropertyType.ObjectReference)
                        throw new InvalidOperationException("Captured reference property is missing: " + reference.path);
                    Object target = ResolveCaptured(reference.target);
                    if (!string.IsNullOrEmpty(reference.target) && target == null) throw new InvalidOperationException("Captured reference target is missing.");
                    if (property.objectReferenceValue != target) property.objectReferenceValue = target;
                }
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private void RestoreFiles()
        {
            RequireSharedFixtureParents();
            foreach (string id in _baseline.trees.Select(tree => tree.avatar).Concat(_baseline.absentComponents).Distinct())
            {
                var avatar = ResolveCaptured(id) as VRCAvatarDescriptor;
                if (avatar != null)
                {
                    string owner = OwnedGeneratedGraphRoot(avatar, requirePayload: false);
                    if (!_baseline.files.Any(file => file.path == owner && file.directory && !file.parentOnly))
                        throw new InvalidOperationException("Generated graph ownership moved outside the captured footprint.");
                }
            }
            foreach (CoveredFile file in _baseline.files.Where(item => !item.compareOnly).OrderByDescending(item => item.path.Length))
            {
                string target = ToAbsoluteProjectPath(file.path);
                if (file.directory)
                {
                    if (Directory.Exists(target))
                    {
                        RejectReparse(target);
                        // Absent parent directories are deleted only if empty: unrelated new
                        // contents are protected, and their mismatch keeps recovery blocked.
                        bool parentOnly = file.parentOnly;
                        if (!parentOnly || !Directory.EnumerateFileSystemEntries(target).Any()) Directory.Delete(target, true);
                    }
                    if (file.exists) CopyDirectory(Path.Combine(_baseline.directory, file.copy), target);
                }
                else
                {
                    bool retainedParent = !file.exists && file.path.EndsWith(".meta", StringComparison.Ordinal)
                        && _baseline.files.Any(parent => parent.parentOnly && file.path == parent.path + ".meta"
                            && Directory.Exists(ToAbsoluteProjectPath(parent.path))
                            && Directory.EnumerateFileSystemEntries(ToAbsoluteProjectPath(parent.path)).Any());
                    if (retainedParent) continue;
                    if (File.Exists(target)) File.Delete(target);
                    if (file.exists)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        File.Copy(Path.Combine(_baseline.directory, file.copy), target);
                    }
                }
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            foreach (CoveredFile file in _baseline.files.Where(item => item.exists && !item.directory && !item.path.EndsWith(".meta", StringComparison.Ordinal)))
                AssetDatabase.ImportAsset(file.path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            // Asset imports may rebuild objects. Rebind only stable asset identities, not
            // deleted scene IDs that Unity may have reassigned to unrelated objects.
            foreach (CoveredObject item in _baseline.objects)
                if (GlobalObjectId.TryParse(item.id, out var id) && id.identifierType == 3) _live[item.id] = ResolveId(item.id);
        }

        private void PublishCorrespondenceAndSave(HashSet<string> initiallyDirty)
        {
            foreach (SceneCopy copy in _baseline.copies)
            {
                Scene scene = SceneManager.GetSceneByPath(copy.scene);
                if (!scene.IsValid() || !scene.isLoaded) throw new InvalidOperationException("Covered scene was closed; operator repair is required.");
                string path = Path.Combine(_baseline.directory, "prepared-" + Guid.NewGuid().ToString("N") + ".unity").Replace('\\', '/');
                if (!EditorSceneManager.SaveScene(scene, path, true)) throw new IOException("Native external scene preparation failed.");
            }
            RecoveryPhaseForTesting?.Invoke("external-scene-prepared");
            // Preparation can flush native editor callbacks. Recheck pristine state at
            // the last pre-save boundary; never classify a re-created pipeline as ambient coverage.
            RestorePipelineAbsence();
            Mapping map = CreateMapping(false);
            // Native subtree restoration assigns new IDs. Compare ambient references only
            // after preparing their captured correspondence, still before saving the target.
            RecoveryPhaseForTesting?.Invoke("before-unrelated-dirty-comparison");
            RequireAbsentComponents();
            ProtectUnrelatedDirtyState(initiallyDirty);
            DurableWrite(Path.Combine(_baseline.directory, "correspondence.json"), JsonUtility.ToJson(map, true));
            foreach (SceneCopy copy in _baseline.copies)
            {
                Scene scene = SceneManager.GetSceneByPath(copy.scene);
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Covered scene save failed.");
            }
            foreach (IdentityPair pair in map.pairs)
                if (DurableId(ResolveCaptured(pair.original)) != pair.current) throw new InvalidOperationException("Prepared correspondence changed during target save.");
            foreach (CoveredTree tree in _baseline.trees)
            {
                string path = ToAbsoluteProjectPath(tree.stage);
                if (!File.Exists(path) && !File.Exists(path + ".meta")) continue;
                if (AssetDatabase.AssetPathToGUID(tree.stage) != tree.stageGuid) throw new InvalidOperationException("Staging cleanup ownership mismatch.");
                if (!AssetDatabase.DeleteAsset(tree.stage)) throw new IOException("Owned staging asset cleanup failed.");
            }
            RecoveryPhaseForTesting?.Invoke("target-scenes-saved");
        }

        private void RestoreSceneSetupAndSelection()
        {
            if (SceneSignature(EditorSceneManager.GetSceneManagerSetup()) != SceneSignature(_baseline.scenes))
            {
                RequireSafeSceneReplacement();
                EditorSceneManager.RestoreSceneManagerSetup(_baseline.scenes);
                LoadCorrespondence(_baseline);
            }
            // Setting activeObject replaces the selection; set it first, then the full set.
            Selection.activeObject = ResolveCaptured(_baseline.active);
            Selection.objects = _baseline.selection.Select(ResolveCaptured).ToArray();

        }

        private void ProtectUnrelatedDirtyState(HashSet<string> initiallyDirty)
        {
            foreach (SceneCopy copy in _baseline.copies)
            {
                Scene scene = SceneManager.GetSceneByPath(copy.scene);
                if (!scene.IsValid() || !scene.isLoaded) throw new InvalidOperationException("Covered scene is not loaded.");
                if (!initiallyDirty.Contains(copy.scene)) continue;
                var covered = new HashSet<string>(_baseline.objects.Where(item => !string.IsNullOrEmpty(item.json)).Select(item => item.id));
                foreach (Object value in LoadedSceneObjects().Where(value => SceneOf(value).path == copy.scene))
                {
                    string id = CanonicalId(value);
                    if (covered.Contains(id)) continue;
                    if (_ownedObjects.Contains(value)) continue;
                    AmbientObject before = _baseline.ambient.FirstOrDefault(item => item.id == id);
                    if (before == null || before.json != CanonicalJson(value))
                        throw new InvalidOperationException("Cleanup would save unrelated dirty scene changes. Save or repair them first: " + copy.scene
                            + " object=" + id + " type=" + value.GetType().FullName);
                }
                foreach (AmbientObject before in _baseline.ambient.Where(item => item.scene == copy.scene && !covered.Contains(item.id)))
                    if (ResolveCaptured(before.id) == null)
                        throw new InvalidOperationException("Cleanup would save an unrelated scene deletion: " + copy.scene);
            }
        }

        private readonly HashSet<Object> _ownedObjects = new HashSet<Object>(SceneObjectReferenceComparer.Instance);

        internal void RunWithFixturePrefabCapture(VRCAvatarDescriptor avatar, Action action)
        {
            string id = avatar == null || _baseline == null ? string.Empty : DurableId(avatar);
            if (string.IsNullOrEmpty(id)
                || (!_baseline.absentComponents.Contains(id) && !_baseline.trees.Any(tree => tree.avatar == id)))
            {
                action();
                return;
            }

            var instantiated = new List<CreatedComponentTree>();
            Exception captureFailure = null;
            void OnInstantiated(VRCAvatarDescriptor owner, GameObject root)
            {
                if (!ReferenceEquals(owner, avatar)) return;
                try
                {
                    var created = CaptureCreatedComponentTree(avatar, root);
                    // The event proves ownership of this root, not additions another
                    // callback may already have made during native instantiation.
                    var template = PrefabUtility.GetCorrespondingObjectFromSource(root);
                    if (template == null)
                        throw new InvalidOperationException("Fixture prefab creation lost its template correspondence.");
                    var expected = new HashSet<Object>(HierarchyObjects(template), SceneObjectReferenceComparer.Instance);
                    if (!created.Members.All(member => expected.Remove(PrefabUtility.GetCorrespondingObjectFromSource(member)))
                        || expected.Count != 0)
                        throw new InvalidOperationException("Fixture prefab creation changed membership before capture.");
                    instantiated.Add(created);
                }
                catch (Exception ex)
                {
                    // The instantiator destroys the root if its signal throws. Preserve
                    // the root and latch recovery outside the callback instead.
                    captureFailure = ex;
                }
            }

            void OnLocalized(MonoBehaviour original, MonoBehaviour replacement)
            {
                foreach (CreatedComponentTree created in instantiated)
                    if (created.Members.Remove(original))
                    {
                        created.Members.Add(replacement);
                        return;
                    }
            }

            ASMLitePrefabCreator.PrefabInstantiated += OnInstantiated;
            ASMLiteFullControllerWiring.LiveComponentLocalized += OnLocalized;
            try { action(); }
            finally
            {
                ASMLitePrefabCreator.PrefabInstantiated -= OnInstantiated;
                ASMLiteFullControllerWiring.LiveComponentLocalized -= OnLocalized;
                try
                {
                    if (captureFailure != null)
                        throw new InvalidOperationException("Could not record exactly which prefab members were created by the fixture.", captureFailure);
                    foreach (CreatedComponentTree created in instantiated)
                        RecordCreatedComponentTree(created);
                }
                catch
                {
                    _recoveryFailed = true;
                    throw;
                }
            }
        }

        private static CreatedComponentTree CaptureCreatedComponentTree(VRCAvatarDescriptor avatar, GameObject root)
        {
            return new CreatedComponentTree
            {
                Avatar = avatar, Root = root, Scene = avatar.gameObject.scene,
                Members = new HashSet<Object>(HierarchyObjects(root), SceneObjectReferenceComparer.Instance)
            };
        }

        private void RecordCreatedComponentTree(CreatedComponentTree created)
        {
            RequireUnchangedCreatedComponentTree(created);
            if (created.Root == null) return;
            RecordCreatedObject(created.Root, created);
            _createdComponentTrees.Add(created);
        }

        private void RecordCreatedObject(GameObject value, CreatedComponentTree created = null)
        {
            // Preparation assigns stable IDs without saving operator scene changes.
            string prepared = Path.Combine(_baseline.directory, "created-prepared-" + Guid.NewGuid().ToString("N") + ".unity").Replace('\\', '/');
            if (!EditorSceneManager.SaveScene(value.scene, prepared, true)) throw new IOException("Created-object preparation failed.");
            if (created != null)
            {
                if (value == null) throw new InvalidOperationException("Fixture-created ASM-Lite root disappeared during identity preparation.");
                RequireUnchangedCreatedComponentTree(created);
            }
            foreach (Object item in HierarchyObjects(value))
            {
                _ownedObjects.Add(item);
                string id = DurableId(item);
                _baseline.created.Add(new IdentityPair { original = id, current = id, type = item.GetType().AssemblyQualifiedName });
            }
            int revision = Directory.GetFiles(_baseline.directory, "baseline-*.json").Length;
            string manifest = Path.Combine(_baseline.directory, "baseline-" + revision.ToString("D4") + ".json");
            DurableWrite(manifest, JsonUtility.ToJson(_baseline, true));
            DurableWrite(Path.Combine(_baseline.directory, "pending-" + revision.ToString("D4") + ".json"), FileHash(manifest));
            DurableWrite(Path.Combine(_baseline.directory, "capture-correspondence-" + revision.ToString("D4") + ".json"),
                JsonUtility.ToJson(CreateMapping(true), true));
        }

        internal static void RequireSafeSceneReplacement()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && (scene.isDirty || string.IsNullOrEmpty(scene.path)))
                    throw new InvalidOperationException("Refusing to close or discard an unrelated unsaved/dirty scene: " + scene.name);
            }
        }

    }
}
