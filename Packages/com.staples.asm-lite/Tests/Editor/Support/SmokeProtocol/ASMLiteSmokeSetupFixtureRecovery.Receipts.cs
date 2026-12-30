using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ASMLite.Tests.Editor
{
    // Receipt schema, immutable copies and clearance for the fixture recovery journal.
    internal sealed partial class ASMLiteSmokeSetupFixtureService
    {
        private static string RecoveryRoot => Path.Combine(ProjectRoot, ".artifacts/asm-lite-fixture-recovery");
        private static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        [Serializable] private sealed class FixtureBaseline
        {
            public int version = 1;
            public string directory, active;
            public string[] selection;
            public SceneSetup[] scenes;
            public List<CoveredObject> objects = new List<CoveredObject>();
            public List<CoveredFile> files = new List<CoveredFile>();
            public List<CoveredTree> trees = new List<CoveredTree>();
            public List<CoveredProperty> properties = new List<CoveredProperty>();
            public List<SceneCopy> copies = new List<SceneCopy>();
            public List<AmbientObject> ambient = new List<AmbientObject>();
            public List<string> absentComponents = new List<string>();
            public List<CoveredPipeline> pipelines = new List<CoveredPipeline>();
            public List<string> ownedScenes = new List<string>();
            public List<IdentityPair> created = new List<IdentityPair>();
        }
        [Serializable] private sealed class CoveredObject
        {
            public string id, type, json, rawJson;
            public ReferenceValue[] references;
        }
        [Serializable] private sealed class ReferenceValue { public string path, target; }
        [Serializable] private sealed class CoveredProperty { public string id, path; public bool value; }
        [Serializable] private sealed class CoveredPipeline { public string avatar, component; }
        [Serializable] private sealed class CoveredFile
        {
            public string path, copy, hash;
            public bool directory, exists, parentOnly, compareOnly;
            public string[] entries;
        }
        [Serializable] private sealed class CoveredTree
        {
            public string root, parent, avatar, scene, stage, stageGuid;
            public int sibling;
            public string[] members;
        }
        [Serializable] private sealed class SceneCopy { public string scene, guid, copy, hash, metaCopy, metaHash; }
        [Serializable] private sealed class AmbientObject { public string id, json, scene; }
        [Serializable] private sealed class Mapping { public string baselineHash; public List<IdentityPair> pairs = new List<IdentityPair>(); }
        [Serializable] private sealed class IdentityPair { public string original, current, source, type; }
        [Serializable] private sealed class Receipt { public int version = 1; public string baselineHash, mapHash; }

        internal static bool CheckRecoveryAdmission(out string detail)
        {
            try
            {
                if (Directory.Exists(RecoveryRoot))
                    foreach (string directory in Directory.GetDirectories(RecoveryRoot))
                    {
                        FixtureBaseline baseline = ReadBaseline(directory);
                        ValidateRecoveryCopies(baseline);
                        string verified = Path.Combine(directory, "verified.json");
                        if (!File.Exists(verified))
                            throw new InvalidOperationException("Pending fixture restoration: " + directory);
                        Receipt receipt = JsonUtility.FromJson<Receipt>(File.ReadAllText(verified));
                        if (receipt == null || receipt.version != 1 || receipt.baselineHash != BaselineHash(directory)
                            || receipt.mapHash != FileHash(Path.Combine(directory, "correspondence.json")))
                            throw new InvalidDataException("Invalid fixture clearance: " + directory);
                        ValidateMapping(baseline, ReadMap(directory));
                        RequireNoStaging(baseline);
                    }
                detail = "Fixture recovery admission passed.";
                return true;
            }
            catch (Exception ex)
            {
                detail = "SETUP_FIXTURE_RECOVERY_BLOCKED: " + ex.Message;
                return false;
            }
        }

        private static void PrepareFileCopy(FixtureBaseline baseline, CoveredFile file)
        {
            if (!file.exists) return;
            string target = Path.Combine(baseline.directory, file.copy);
            if (file.directory)
            {
                if (Directory.Exists(target))
                {
                    if (DirectoryHash(target) != file.hash) throw new InvalidDataException("Recovery directory hash mismatch.");
                    return;
                }
                Directory.CreateDirectory(target);
                foreach (string entry in file.entries.Where(entry => entry.EndsWith("/", StringComparison.Ordinal)))
                    Directory.CreateDirectory(Path.Combine(target, entry.TrimEnd('/')));
                foreach (string entry in file.entries.Where(entry => !entry.EndsWith("/", StringComparison.Ordinal)))
                    CopyVerified(Path.Combine(ToAbsoluteProjectPath(file.path), entry), Path.Combine(target, entry), FileHash(Path.Combine(ToAbsoluteProjectPath(file.path), entry)));
                if (DirectoryHash(target) != file.hash) throw new InvalidDataException("Prepared recovery directory mismatch.");
            }
            else CopyVerified(ToAbsoluteProjectPath(file.path), target, file.hash);
        }

        private static void PublishClearance(FixtureBaseline baseline)
        {
            ValidateRecoveryCopies(baseline);
            ValidateMapping(baseline, ReadMap(baseline.directory));
            RequireNoStaging(baseline);
            string mapPath = Path.Combine(baseline.directory, "correspondence.json");
            if (!File.Exists(mapPath)) DurableWrite(mapPath, JsonUtility.ToJson(ReadMap(baseline.directory), true));
            DurableWrite(Path.Combine(baseline.directory, "verified.json"), JsonUtility.ToJson(new Receipt
            { baselineHash = BaselineHash(baseline.directory), mapHash = FileHash(Path.Combine(baseline.directory, "correspondence.json")) }));
        }

        private static FixtureBaseline ReadBaseline(string directory)
        {
            if (Directory.EnumerateFiles(directory, "*.preparing", SearchOption.AllDirectories).Any()) throw new InvalidDataException("Incomplete fixture recovery preparation: " + directory);
            string[] manifests = Directory.GetFiles(directory, "baseline-*.json").OrderBy(path => path, StringComparer.Ordinal).ToArray();
            if (manifests.Length == 0) throw new InvalidDataException("Missing fixture baseline: " + directory);
            for (int i = 0; i < manifests.Length; i++)
            {
                if (Path.GetFileName(manifests[i]) != "baseline-" + i.ToString("D4") + ".json"
                    || File.ReadAllText(Path.Combine(directory, "pending-" + i.ToString("D4") + ".json")) != FileHash(manifests[i]))
                    throw new InvalidDataException("Incomplete fixture pending publication.");
            }
            FixtureBaseline baseline = JsonUtility.FromJson<FixtureBaseline>(File.ReadAllText(manifests.Last()));
            if (baseline == null || baseline.version != 1 || baseline.scenes == null || baseline.selection == null
                || baseline.objects == null || baseline.files == null || baseline.copies == null || baseline.trees == null
                || baseline.properties == null || baseline.absentComponents == null || baseline.ambient == null || baseline.created == null || baseline.ownedScenes == null
                || !string.Equals(Path.GetFullPath(baseline.directory), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unsupported or incomplete fixture baseline.");
            // Older retained baselines did not admit SDK-created pipeline components.
            // Keep their existing coverage and refusal behavior without rewriting them.
            if (baseline.pipelines == null) baseline.pipelines = new List<CoveredPipeline>();
            foreach (CoveredFile file in baseline.files) { SafeAssetPath(file.path); SafeRecoveryMember(directory, file.copy); }
            foreach (SceneCopy copy in baseline.copies) { SafeAssetPath(copy.scene); SafeRecoveryMember(directory, copy.copy); SafeRecoveryMember(directory, copy.metaCopy); }
            foreach (CoveredTree tree in baseline.trees)
                if (!Regex.IsMatch(tree.stage ?? string.Empty, @"\AAssets/ASMLiteFixtureStage-[0-9a-f]{32}\.unity\z") || !Regex.IsMatch(tree.stageGuid ?? string.Empty, @"\A[0-9a-f]{32}\z"))
                    throw new InvalidDataException("Invalid staging ownership.");
            if (baseline.objects.Select(item => item.id).Distinct().Count() != baseline.objects.Count
                || baseline.files.Select(item => item.path).Distinct().Count() != baseline.files.Count)
                throw new InvalidDataException("Duplicate baseline coverage.");
            return baseline;
        }

        private static void ValidateRecoveryCopies(FixtureBaseline baseline)
        {
            ReadBaseline(baseline.directory);
            foreach (SceneCopy copy in baseline.copies)
                if (FileHash(Path.Combine(baseline.directory, copy.copy)) != copy.hash || FileHash(Path.Combine(baseline.directory, copy.metaCopy)) != copy.metaHash)
                    throw new InvalidDataException("Immutable scene recovery copy is corrupt.");
            foreach (CoveredFile file in baseline.files.Where(item => item.exists))
                if ((file.directory ? DirectoryHash(Path.Combine(baseline.directory, file.copy)) : FileHash(Path.Combine(baseline.directory, file.copy))) != file.hash)
                    throw new InvalidDataException("Immutable file recovery copy is corrupt.");
        }

        private static void RequireNoStaging(FixtureBaseline baseline)
        {
            foreach (CoveredTree tree in baseline.trees)
                if (File.Exists(ToAbsoluteProjectPath(tree.stage)) || File.Exists(ToAbsoluteProjectPath(tree.stage + ".meta")) || SceneManager.GetSceneByPath(tree.stage).IsValid())
                    throw new InvalidOperationException("Recorded fixture staging has not been explicitly cleaned up.");
        }

        private static string BaselineHash(string directory)
        {
            return TextHash(string.Join("\n", Directory.GetFiles(directory, "baseline-*.json").OrderBy(path => path, StringComparer.Ordinal).Select(FileHash)));
        }
        private static Mapping ReadMap(string directory)
        {
            string path = Path.Combine(directory, "correspondence.json");
            if (!File.Exists(path)) path = Directory.GetFiles(directory, "capture-correspondence-*.json")
                .OrderBy(member => member, StringComparer.Ordinal).Last();
            return JsonUtility.FromJson<Mapping>(File.ReadAllText(path));
        }

        private static string SafeAssetPath(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal) || path.Contains('\\')
                || path.Contains(':') || path.Split('/').Any(part => part == "." || part == ".." || string.IsNullOrEmpty(part)))
                throw new InvalidDataException("Recovery resource is not a confined Assets path.");
            RejectReparse(ToAbsoluteProjectPath(path));
            return path;
        }
        private static void SafeRecoveryMember(string directory, string name)
        {
            if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name || name == "." || name == "..") throw new InvalidDataException("Recovery member escapes its directory.");
            RejectReparse(Path.Combine(directory, name));
        }
        private static void RejectReparse(string path)
        {
            for (string current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
                if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Recovery does not follow reparse points: " + current);
        }
        private static string[] DirectoryEntries(string path)
        {
            RejectReparse(path);
            if (!Directory.Exists(path)) return Array.Empty<string>();
            var entries = new List<string>();
            foreach (string member in Directory.EnumerateFileSystemEntries(path))
            {
                RejectReparse(member);
                string name = Path.GetFileName(member);
                if (Directory.Exists(member))
                {
                    entries.Add(name + "/");
                    entries.AddRange(DirectoryEntries(member).Select(child => name + "/" + child));
                }
                else entries.Add(name);
            }
            return entries.OrderBy(value => value, StringComparer.Ordinal).ToArray();
        }
        private static string DirectoryHash(string path)
        {
            if (!Directory.Exists(path)) return string.Empty;
            return TextHash(string.Join("\n", DirectoryEntries(path).Select(entry => entry.EndsWith("/", StringComparison.Ordinal) ? entry : entry + "|" + FileHash(Path.Combine(path, entry)))));
        }
        private static string TextHash(string value)
        {
            using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(value)));
        }
        private static string FileHash(string path)
        {
            RejectReparse(path);
            using (var sha = SHA256.Create()) using (var input = File.OpenRead(path)) return Hex(sha.ComputeHash(input));
        }
        private static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
        private static void CopyVerified(string source, string target, string expected)
        {
            if (!File.Exists(target))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using (var input = File.OpenRead(source)) using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { input.CopyTo(output); output.Flush(true); }
            }
            if (FileHash(target) != expected) throw new InvalidDataException("Recovery copy verification failed: " + target);
        }
        private static void DurableWrite(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".preparing";
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
            File.Move(temporary, path);
        }
    }
}
