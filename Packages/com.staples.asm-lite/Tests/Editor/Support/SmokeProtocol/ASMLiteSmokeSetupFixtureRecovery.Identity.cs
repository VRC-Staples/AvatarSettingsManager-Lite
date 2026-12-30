using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

namespace ASMLite.Tests.Editor
{
    // Captured identities and comparison-only evidence for fixture recovery.
    internal sealed partial class ASMLiteSmokeSetupFixtureService
    {
        [Serializable] private sealed class SetupValue { public SceneSetup[] scenes; }

        private sealed class SceneObjectReferenceComparer : IEqualityComparer<Object>
        {
            internal static readonly SceneObjectReferenceComparer Instance = new SceneObjectReferenceComparer();
            public bool Equals(Object left, Object right) => ReferenceEquals(left, right);
            public int GetHashCode(Object value) => RuntimeHelpers.GetHashCode(value);
        }

        private readonly Dictionary<string, Object> _live = new Dictionary<string, Object>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _reverse = new Dictionary<string, string>(StringComparer.Ordinal);

        private Mapping CreateMapping(bool capture)
        {
            _reverse.Clear();
            var map = new Mapping { baselineHash = BaselineHash(_baseline.directory) };
            foreach (string original in CapturedIdentities(_baseline))
            {
                Object value = ResolveCaptured(original);
                string type = value != null ? value.GetType().AssemblyQualifiedName
                    : _baseline.objects.FirstOrDefault(item => item.id == original)?.type;
                if (type == null || (!capture && value == null))
                    throw new InvalidOperationException("Captured identity cannot be mapped: " + original);
                string current = capture ? original : DurableId(value);
                CoveredTree tree = _baseline.trees.FirstOrDefault(item => item.members.Contains(original));
                string source = tree == null ? string.Empty : SnapshotIdentity(original,
                    _baseline.copies.Single(copy => copy.scene == tree.scene).guid, tree.stageGuid);
                map.pairs.Add(new IdentityPair { original = original, current = current, source = source, type = type });
                _reverse.Add(current, original);
            }
            ValidateMapping(_baseline, map);
            return map;
        }

        private bool CompareBaseline(out string detail)
        {
            if (_baseline == null) return CheckRecoveryAdmission(out detail);
            try
            {
                ValidateRecoveryCopies(_baseline);
                foreach (SceneCopy copy in _baseline.copies)
                    if (!SceneManager.GetSceneByPath(copy.scene).isLoaded || SceneManager.GetSceneByPath(copy.scene).isDirty)
                        throw new InvalidOperationException("Covered scene must be loaded and saved for baseline proof.");
                if (SceneSignature(EditorSceneManager.GetSceneManagerSetup()) != SceneSignature(_baseline.scenes)) throw new InvalidOperationException("Scene order/load/active state differs from capture.");
                if (!Selection.objects.Select(CanonicalId).SequenceEqual(_baseline.selection) || CanonicalId(Selection.activeObject) != _baseline.active)
                    throw new InvalidOperationException("Full selection or active object differs from capture.");
                RequireSharedFixtureParents();
                foreach (CoveredFile file in _baseline.files)
                {
                    if (file.compareOnly) continue;
                    string path = ToAbsoluteProjectPath(file.path);
                    bool exists = file.directory ? Directory.Exists(path) : File.Exists(path);
                    if (exists != file.exists || (exists && (file.directory ? DirectoryHash(path) : FileHash(path)) != file.hash))
                        throw new InvalidOperationException("Covered bytes/metadata differ: " + file.path);
                }
                foreach (CoveredObject item in _baseline.objects)
                {
                    Object value = ResolveCaptured(item.id);
                    if (value == null || value.GetType().AssemblyQualifiedName != item.type) throw new InvalidOperationException("Covered identity/type mismatch: " + item.id);
                    if (EditorUtility.IsPersistent(value) && EditorUtility.IsDirty(value))
                        throw new InvalidOperationException("Covered asset has unsaved state: " + item.id);
                    if (!string.IsNullOrEmpty(item.json) && CanonicalJson(value) != item.json) throw new InvalidOperationException("Covered serialized state differs: " + item.id);
                    var serialized = new SerializedObject(value);
                    foreach (ReferenceValue reference in item.references)
                    {
                        var property = serialized.FindProperty(reference.path);
                        if (property == null || CanonicalId(property.objectReferenceValue) != reference.target) throw new InvalidOperationException("Covered reference differs: " + reference.path);
                    }
                }
                foreach (CoveredProperty item in _baseline.properties)
                {
                    Object value = ResolveCaptured(item.id);
                    if (value == null || new SerializedObject(value).FindProperty(item.path)?.boolValue != item.value)
                        throw new InvalidOperationException("Covered property differs: " + item.path);
                }
                foreach (CoveredTree tree in _baseline.trees)
                {
                    var root = ResolveCaptured(tree.root) as GameObject;
                    if (root == null || root.scene.path != tree.scene || CanonicalId(root.transform.parent) != tree.parent
                        || root.transform.GetSiblingIndex() != tree.sibling || !new HashSet<string>(HierarchyObjects(root).Select(CanonicalId)).SetEquals(tree.members))
                        throw new InvalidOperationException("Covered hierarchy/correspondence differs from capture.");
                }
                RequireAbsentComponents();
                foreach (CoveredPipeline item in _baseline.pipelines)
                    if (!(ResolveCaptured(item.avatar) is VRCAvatarDescriptor avatar)
                        || CanonicalId(avatar.GetComponent<VRC.Core.PipelineManager>()) != item.component)
                        throw new InvalidOperationException("Covered pipeline presence differs from capture.");
                foreach (IdentityPair created in _baseline.created)
                    if (ResolveId(created.current) != null)
                        throw new InvalidOperationException("Fixture-created object absence cannot be proved: " + created.current);
                RequireNoStaging(_baseline);
                detail = "Captured fixture baseline comparison passed.";
                return true;
            }
            catch (Exception ex) { detail = ex.Message; return false; }
        }

        private void RequireAbsentComponents()
        {
            foreach (string id in _baseline.absentComponents)
                if (!(ResolveCaptured(id) is VRCAvatarDescriptor avatar) || avatar.GetComponentInChildren<ASMLiteComponent>(true) != null)
                    throw new InvalidOperationException("Covered component absence differs from capture.");
        }

        [MenuItem("Tools/ASM-Lite/Smoke/Verify Repaired Fixture Baseline")]
        private static void VerifyRepairedFixtureBaselineMenu()
        {
            if (!VerifyRepairedFixtureBaseline(out string detail)) Debug.LogError(detail);
            else Debug.Log(detail);
        }

        internal static bool VerifyRepairedFixtureBaseline(out string detail)
        {
            try
            {
                if (!Directory.Exists(RecoveryRoot)) { detail = "No fixture recovery baseline exists."; return false; }
                string[] pending = Directory.GetDirectories(RecoveryRoot).Where(directory => !File.Exists(Path.Combine(directory, "verified.json"))).ToArray();
                if (pending.Length == 0) return CheckRecoveryAdmission(out detail);
                foreach (string directory in pending)
                {
                    var service = new ASMLiteSmokeSetupFixtureService { _baseline = ReadBaseline(directory) };
                    ValidateRecoveryCopies(service._baseline);
                    service.LoadCorrespondence(service._baseline);
                    if (!service.CompareBaseline(out detail)) return false;
                    PublishClearance(service._baseline);
                }
                return CheckRecoveryAdmission(out detail);
            }
            catch (Exception ex) { detail = "SETUP_FIXTURE_RECOVERY_BLOCKED: " + ex.Message; return false; }
        }

        private void LoadCorrespondence(FixtureBaseline baseline)
        {
            Mapping map = ReadMap(baseline.directory);
            ValidateMapping(baseline, map);
            _live.Clear(); _reverse.Clear();
            foreach (IdentityPair pair in map.pairs)
            {
                Object value = ResolveId(pair.current);
                if (value == null || value.GetType().AssemblyQualifiedName != pair.type) throw new InvalidDataException("Retained correspondence cannot resolve the captured type.");
                _live.Add(pair.original, value); _reverse.Add(pair.current, pair.original);
            }
        }

        private static IEnumerable<string> CapturedIdentities(FixtureBaseline baseline)
        {
            return baseline.objects.Select(item => item.id)
                .Concat(baseline.objects.SelectMany(item => item.references.Select(reference => reference.target)))
                .Concat(baseline.properties.Select(item => item.id)).Concat(baseline.absentComponents)
                .Concat(baseline.pipelines.SelectMany(item => new[] { item.avatar, item.component }))
                .Concat(baseline.trees.Select(item => item.parent)).Concat(baseline.selection).Append(baseline.active)
                .Where(value => !string.IsNullOrEmpty(value)).Distinct(StringComparer.Ordinal);
        }

        private static void ValidateMapping(FixtureBaseline baseline, Mapping map)
        {
            string[] identities = CapturedIdentities(baseline).ToArray();
            if (map == null || map.baselineHash != BaselineHash(baseline.directory) || map.pairs == null || map.pairs.Count != identities.Length
                || !new HashSet<string>(map.pairs.Select(pair => pair.original)).SetEquals(identities)
                || map.pairs.Select(pair => pair.current).Distinct().Count() != identities.Length)
                throw new InvalidDataException("Incomplete or duplicate fixture correspondence.");
            foreach (IdentityPair pair in map.pairs)
            {
                if (!GlobalObjectId.TryParse(pair.current, out var current) || current.targetObjectId == 0 || string.IsNullOrEmpty(pair.type))
                    throw new InvalidDataException("Invalid mapped fixture identity.");
                CoveredTree tree = baseline.trees.FirstOrDefault(item => item.members.Contains(pair.original));
                if (tree != null && pair.source != SnapshotIdentity(pair.original, baseline.copies.Single(copy => copy.scene == tree.scene).guid, tree.stageGuid))
                    throw new InvalidDataException("Mapped fixture identity lacks snapshot provenance.");
                if (tree == null && pair.current != pair.original) throw new InvalidDataException("Uncovered identity must not be replaced.");
            }
        }

        private static string SceneSignature(SceneSetup[] setup) => JsonUtility.ToJson(new SetupValue { scenes = setup });
        private void Remember(Object value)
        {
            if (value == null) return;
            string id = DurableId(value);
            // A later capture must not rebind a destroyed scene object to a new
            // native object that happens to have been assigned the same saved ID.
            if (!_live.ContainsKey(id) || EditorUtility.IsPersistent(value)) _live[id] = value;
        }
        private Object ResolveCaptured(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (_live.TryGetValue(id, out Object value)) return value;
            Object resolved = ResolveId(id);
            if (resolved != null && EditorUtility.IsPersistent(resolved)) return resolved;
            return null; // Never resolve a deleted scene ID into a possibly unrelated replacement.
        }
        private string CanonicalId(Object value)
        {
            if (value == null) return string.Empty;
            string id = DurableId(value);
            return _reverse.TryGetValue(id, out string original) ? original : id;
        }
        private static Object ResolveId(string id) => GlobalObjectId.TryParse(id, out var parsed) ? GlobalObjectId.GlobalObjectIdentifierToObjectSlow(parsed) : null;
        private static string DurableId(Object value)
        {
            if (value == null) return string.Empty;
            GlobalObjectId id = GlobalObjectId.GetGlobalObjectIdSlow(value);
            if (id.targetObjectId == 0 || GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) != value)
                throw new InvalidOperationException("Object is not restart-resolvable; save a supported baseline before mutation: " + value.name + " type=" + value.GetType().FullName + " path=" + AssetDatabase.GetAssetPath(value) + " id=" + id);
            return id.ToString();
        }
        private static Scene SceneOf(Object value) => value is GameObject go ? go.scene : (value is Component component ? component.gameObject.scene : default);
        private static IEnumerable<Object> LoadedSceneObjects()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                foreach (GameObject root in scene.GetRootGameObjects())
                    foreach (Object value in HierarchyObjects(root)) yield return value;
            }
        }
        private static IEnumerable<Object> HierarchyObjects(GameObject root)
        {
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
            {
                yield return transform.gameObject;
                foreach (Component component in transform.GetComponents<Component>())
                {
                    if (component == null) throw new InvalidOperationException("Missing-script hierarchies are not supported fixture baselines.");
                    yield return component;
                }
            }
        }
        private static string SnapshotIdentity(string original, string guid, string stageGuid)
        {
            string[] parts = original.Split('-');
            if (parts.Length != 5 || parts[1] != "2" || parts[2] != guid || parts[4] != "0")
                throw new InvalidDataException("Snapshot correspondence supports only saved non-prefab scene objects.");
            parts[2] = stageGuid;
            return string.Join("-", parts);
        }
        private ReferenceValue[] ReferenceValues(Object value)
        {
            var result = new List<ReferenceValue>();
            var iterator = new SerializedObject(value).GetIterator();
            var visited = new HashSet<long>();
            bool enter = true;
            while (iterator.Next(enter))
            {
                enter = iterator.propertyType != SerializedPropertyType.ManagedReference || visited.Add(iterator.managedReferenceId);
                if (iterator.propertyType == SerializedPropertyType.ObjectReference)
                {
                    try { result.Add(new ReferenceValue { path = iterator.propertyPath, target = CanonicalId(iterator.objectReferenceValue) }); }
                    catch (InvalidOperationException ex)
                    {
                        throw new InvalidOperationException(ex.Message + " owner=" + value.GetType().FullName + " property=" + iterator.propertyPath);
                    }
                }
            }
            return result.ToArray();
        }
        private string CanonicalJson(Object value)
        {
            string json = EditorJsonUtility.ToJson(value);
            return Regex.Replace(json, @"""instanceID""\s*:\s*(-?\d+)", match =>
            {
                int instance = int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                Object reference = instance == 0 ? null : EditorUtility.InstanceIDToObject(instance);
                if (instance != 0 && reference == null) throw new InvalidOperationException("Serialized reference cannot be identified.");
                try { return "\"instanceID\":\"" + CanonicalId(reference) + "\""; }
                catch (InvalidOperationException ex)
                {
                    throw new InvalidOperationException(ex.Message + " owner=" + value.GetType().FullName);
                }
            });
        }
    }
}
