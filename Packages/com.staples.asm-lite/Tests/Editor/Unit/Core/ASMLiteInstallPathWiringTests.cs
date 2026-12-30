using System;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using ASMLite.Editor;

namespace VF.Model.Feature
{
    [Serializable]
    internal class FullController
    {
        public ControllerEntry[] controllers = Array.Empty<ControllerEntry>();
        public MenuEntry[] menus = Array.Empty<MenuEntry>();
        public ParameterEntry[] prms = Array.Empty<ParameterEntry>();
        public string[] smoothedPrms = Array.Empty<string>();
        public string[] globalParams = Array.Empty<string>();
        public ObjectRef controller = new ObjectRef();
        public ObjectRef menu = new ObjectRef();
        public ObjectRef parameters = new ObjectRef();
    }

    [Serializable]
    internal class BrokenFullController
    {
        public ControllerEntry[] controllers = Array.Empty<ControllerEntry>();
        public MenuEntryWithoutPrefix[] menus = Array.Empty<MenuEntryWithoutPrefix>();
        public ParameterEntry[] prms = Array.Empty<ParameterEntry>();
        public string[] smoothedPrms = Array.Empty<string>();
        public string[] globalParams = Array.Empty<string>();
        public ObjectRef controller = new ObjectRef();
        public ObjectRef menu = new ObjectRef();
        public ObjectRef parameters = new ObjectRef();
    }

    [Serializable]
    internal class ControllerEntry
    {
        public ObjectRef controller = new ObjectRef();
        public int type;
    }

    [Serializable]
    internal class MenuEntry
    {
        public ObjectRef menu = new ObjectRef();
        public string prefix = string.Empty;
    }

    [Serializable]
    internal class MenuEntryWithoutPrefix
    {
        public ObjectRef menu = new ObjectRef();
    }

    [Serializable]
    internal class ParameterEntry
    {
        public ObjectRef parameters = new ObjectRef();
        public ObjectRef parameter = new ObjectRef();
        public UnityEngine.Object objRef;
    }

    [Serializable]
    internal class ObjectRef
    {
        public UnityEngine.Object objRef;
    }
}

namespace ASMLite.Tests.Editor
{
    [TestFixture]
    [Category("Headless")]
    public class ASMLiteInstallPathWiringTests
    {
        private const string SuiteName = nameof(ASMLiteInstallPathWiringTests);

        [Test]
        public void LiveWiring_NullComponent_FailsClosedToEmptyPrefix()
        {
            var go = new GameObject("NullComponent");
            try
            {
                Assert.IsTrue(ASMLiteFullControllerWiring.TryRefreshLiveFullControllerWiring(go, null, "Null Component"),
                    "live FullController wiring should fail closed and still complete when no ASM-Lite component is available.");

                var vf = ASMLiteTestFixtures.FindLiveVrcFuryComponent(go);
                Assert.IsNotNull(vf,
                    "live FullController wiring should still create a VF.Model.VRCFury payload for the target root.");
                Assert.AreEqual(string.Empty, ASMLiteTestFixtures.ReadSerializedMenuPrefix(vf),
                    "null component input must fail closed to empty prefix through the actual FullController wiring path.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void FullControllerAssetReferenceSync_MissingPrefixField_FailsClosedWithoutThrowing()
        {
            var go = new GameObject("PrefixSchemaDrift");
            try
            {
                var component = go.AddComponent<ASMLiteComponent>();
                component.useCustomInstallPath = true;
                component.customInstallPath = "Avatars/Custom";

                var vf = go.AddComponent<VF.Model.VRCFury>();
                vf.content = new VF.Model.Feature.BrokenFullController
                {
                    controllers = new[] { new VF.Model.Feature.ControllerEntry() },
                    menus = new[] { new VF.Model.Feature.MenuEntryWithoutPrefix() },
                    prms = new[] { new VF.Model.Feature.ParameterEntry() },
                    globalParams = new[] { string.Empty }
                };

                var serializedVf = new SerializedObject(vf);
                serializedVf.Update();

                Assert.DoesNotThrow(() =>
                {
                    var diagnostic = ASMLiteFullControllerInstallPathHelper.TryApplyMenuPrefixWithDiagnostics(serializedVf, component);
                    ASMLiteTestFixtures.RecordBuildDiagnosticFailure(
                        SuiteName,
                        nameof(FullControllerAssetReferenceSync_MissingPrefixField_FailsClosedWithoutThrowing),
                        diagnostic);
                    Assert.IsFalse(diagnostic.Success,
                        "schema drift with a missing FullController menu-prefix field must fail closed without writing partial state.");
                    Assert.AreEqual(ASMLiteDiagnosticCodes.Drift.MissingMenuPrefixPath, diagnostic.Code,
                        "missing FullController prefix path must emit deterministic DRIFT-203.");
                    Assert.AreEqual(ASMLiteDriftProbe.MenuPrefixPath, diagnostic.ContextPath,
                        "DRIFT-203 diagnostics must include the exact missing prefix path.");
                });
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void BuildSync_PropagatesCustomInstallPathToLiveFullControllerPrefix()
        {
            var ctx = ASMLiteTestFixtures.CreateTestAvatar();
            try
            {
                Assert.IsNotNull(ctx?.Comp, "fixture creation failed to produce ASMLite component.");

                var component = ctx.Comp;
                component.useCustomInstallPath = true;
                component.customInstallPath = "  Avatars/UploadSync  ";

                var vf = ASMLiteTestFixtures.EnsureLiveFullControllerPayload(component);
                var beforeSo = new SerializedObject(vf);
                beforeSo.Update();
                var beforePrefix = beforeSo.FindProperty("content.menus.Array.data[0].prefix");
                Assert.IsNotNull(beforePrefix,
                    "expected FullController prefix field at content.menus.Array.data[0].prefix before Build().");
                Assert.AreEqual(string.Empty, beforePrefix.stringValue,
                    "setup should start from empty prefix before Build() sync.");

                int buildResult = ASMLiteBuilder.Build(component);
                Assert.GreaterOrEqual(buildResult, 0,
                    $"Build() should succeed while syncing install prefix. result={buildResult}.");

                var afterSo = new SerializedObject(vf);
                afterSo.Update();
                var afterPrefix = afterSo.FindProperty("content.menus.Array.data[0].prefix");
                Assert.IsNotNull(afterPrefix,
                    "expected FullController prefix field at content.menus.Array.data[0].prefix after Build().");
                Assert.AreEqual("Avatars/UploadSync", afterPrefix.stringValue,
                    "Build() must propagate trimmed custom install path into live FullController menu prefix for preprocess/upload parity.");
            }
            finally
            {
                ASMLiteTestFixtures.TearDownTestAvatar(ctx?.AvatarGo);
            }
        }

        [Test, Category("Integration")]
        public void BuildSync_PrefabInstance_UsesRoutingHelperAndClearsPrefixOverride()
        {
            var packageGeneratedAssetsSnapshot = ASMLiteGeneratedAssetsFolderSnapshot.Capture(SuiteName);
            var packagePrefabSnapshot = PackageAssetSnapshot.Capture(ASMLiteAssetPaths.Prefab);
            var ctx = ASMLiteTestFixtures.CreateTestAvatar();
            ASMLite.Editor.ASMLiteWindow window = null;
            try
            {
                UnityEngine.Object.DestroyImmediate(ctx.Comp.gameObject);
                ctx.Comp = null;

                window = ScriptableObject.CreateInstance<ASMLite.Editor.ASMLiteWindow>();
                window.SelectAvatarForAutomation(ctx.AvDesc);
                window.AddPrefabForAutomation();

                var component = ctx.AvDesc.GetComponentInChildren<ASMLiteComponent>(true);
                Assert.IsNotNull(component,
                    "prefab-instance rebuild characterization requires AddPrefabForAutomation() to attach ASM-Lite first.");
                Assert.IsTrue(PrefabUtility.IsPartOfPrefabInstance(component.gameObject),
                    "AddPrefabForAutomation() should attach ASM-Lite as a prefab instance before rebuild routing checks.");

                component.useCustomInstallPath = true;
                component.customInstallPath = "  Tools/PrefabRouting  ";
                window.SelectAvatarForAutomation(ctx.AvDesc);
                window.RebuildForAutomation();

                var liveVf = ASMLiteTestFixtures.FindLiveVrcFuryComponent(component.gameObject);
                Assert.IsNotNull(liveVf,
                    "prefab-instance rebuild should keep a live VF.Model.VRCFury component on the ASM-Lite object.");
                Assert.AreEqual(string.Empty, ASMLiteTestFixtures.ReadSerializedMenuPrefix(liveVf),
                    "prefab-instance rebuilds must clear direct FullController menu-prefix overrides after routing through the helper object.");
                AssertRoutingHelperPaths(ctx.AvDesc, "Settings Manager", "Tools/PrefabRouting/Settings Manager",
                    "prefab-instance rebuild should route install-path changes through the deterministic avatar helper object.");

                var helper = ctx.AvDesc.transform.Find("ASM-Lite Install Path Routing");
                var routingFeature = ASMLiteTestFixtures.FindLiveVrcFuryComponent(helper.gameObject);
                component.useCustomRootName = true;
                component.customRootName = "Preset Archive";
                component.customInstallPath = "Tools/Moved";
                var updated = ASMLiteBuilder.TrySyncInstallPathRoutingWithDiagnostics(component);

                Assert.IsTrue(updated.Success, updated.ToLogString());
                Assert.AreSame(helper, ctx.AvDesc.transform.Find("ASM-Lite Install Path Routing"));
                Assert.AreSame(routingFeature, ASMLiteTestFixtures.FindLiveVrcFuryComponent(helper.gameObject));
                AssertRoutingHelperPaths(ctx.AvDesc, "Preset Archive", "Tools/Moved/Preset Archive",
                    "A root label change should update the existing helper whose old source is still in the generated menu.");

                component.useCustomInstallPath = false;
                var cleared = ASMLiteBuilder.TrySyncInstallPathRoutingWithDiagnostics(component);

                Assert.IsTrue(cleared.Success, cleared.ToLogString());
                Assert.IsTrue(helper == null, "Root placement should remove only the identified ASM-Lite helper.");
            }
            finally
            {
                if (window != null)
                    UnityEngine.Object.DestroyImmediate(window);
                packageGeneratedAssetsSnapshot.Restore();
                packagePrefabSnapshot.Restore();
                ASMLiteTestFixtures.TearDownTestAvatar(ctx?.AvatarGo);
            }
        }

        [Test]
        public void TrySyncInstallPathRouting_PrefabInstance_CustomPathFailsWhenMoveMenuRoutingUnavailable()
        {
            var prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ASMLiteAssetPaths.Prefab);
            GameObject prefabInstance = null;
            GameObject avatarRoot = null;

            try
            {
                Assert.IsNotNull(prefabAsset,
                    $"expected package prefab asset at '{ASMLiteAssetPaths.Prefab}' for prefab-instance routing failure coverage.");

                prefabInstance = PrefabUtility.InstantiatePrefab(prefabAsset) as GameObject;
                Assert.IsNotNull(prefabInstance,
                    "expected prefab instantiation to produce a GameObject instance.");

                var component = prefabInstance.GetComponent<ASMLiteComponent>();
                if (component == null)
                    component = prefabInstance.AddComponent<ASMLiteComponent>();
                component.useCustomInstallPath = true;
                component.customInstallPath = "Tools/BlockedRouting";
                foreach (var feature in ASMLiteTestFixtures.FindLiveVrcFuryComponents(prefabInstance))
                    UnityEngine.Object.DestroyImmediate(feature);
                var liveVf = prefabInstance.AddComponent<VF.Model.VRCFury>();
                liveVf.content = new VF.Model.Feature.FullController
                {
                    controllers = new[] { ASMLiteTestFixtures.CreateFixtureFxEnrollment(component) },
                    menus = new[]
                    {
                        new VF.Model.Feature.MenuEntry
                        {
                            prefix = "Stale/Prefix"
                        }
                    }
                };

                Assert.IsNotNull(component,
                    "expected prefab instance to preserve the ASMLiteComponent.");
                Assert.IsNotNull(liveVf,
                    "expected prefab instance to provide a live VF.Model.VRCFury payload for stale-prefix clearing coverage.");
                Assert.IsTrue(PrefabUtility.IsPartOfPrefabInstance(component.gameObject),
                    "regression coverage requires the target component to be part of a prefab instance.");
                Assert.AreEqual("Stale/Prefix", ASMLiteTestFixtures.ReadSerializedMenuPrefix(liveVf),
                    "setup should start with a stale direct FullController prefix override before sync.");

                var diagnostic = ASMLiteBuilder.TrySyncInstallPathRoutingWithDiagnostics(component);
                Assert.IsFalse(diagnostic.Success,
                    "prefab-instance install-path sync must fail closed when a custom install prefix is enabled but MoveMenu routing cannot be created.");
                Assert.AreEqual(ASMLiteDiagnosticCodes.Build.InstallPrefixSyncFailed, diagnostic.Code,
                    "routing failure should surface the deterministic build diagnostic for install-prefix sync failure.");
                Assert.AreEqual("VRCAvatarDescriptor", diagnostic.ContextPath);
                Assert.AreEqual("Stale/Prefix", ASMLiteTestFixtures.ReadSerializedMenuPrefix(liveVf),
                    "An unavailable routing target must fail before clearing the live prefix.");

                const string helperName = "ASM-Lite Install Path Routing";
                Assert.IsNull(prefabInstance.transform.Find(helperName));
                avatarRoot = new GameObject("RoutingCollisionAvatar");
                var avatar = avatarRoot.AddComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
                prefabInstance.transform.SetParent(avatarRoot.transform, false);
                var collision = new GameObject(helperName);
                collision.transform.SetParent(avatarRoot.transform, false);

                void AssertCollisionIsPreserved(string reason, int expectedChildCount)
                {
                    foreach (bool useCustomPath in new[] { true, false })
                    {
                        component.useCustomInstallPath = useCustomPath;
                        var result = ASMLiteBuilder.TrySyncInstallPathRoutingWithDiagnostics(component);

                        Assert.IsFalse(result.Success, $"Expected collision failure with custom path {useCustomPath}.");
                        Assert.AreEqual(ASMLiteDiagnosticCodes.Build.InstallPrefixSyncFailed, result.Code);
                        Assert.AreEqual(helperName, result.ContextPath);
                        StringAssert.Contains(reason, result.Message);
                        Assert.AreSame(avatarRoot.transform, collision.transform.parent);
                        Assert.AreEqual(expectedChildCount, avatarRoot.transform.childCount);
                        Assert.AreEqual("Stale/Prefix", ASMLiteTestFixtures.ReadSerializedMenuPrefix(liveVf));
                    }
                }

                AssertCollisionIsPreserved("not a standalone", 2);
                Assert.AreEqual(1, collision.GetComponents<Component>().Length,
                    "Sync must not add a VRCFury component to the same-named object.");

                var vfType = ASMLiteFullControllerWiring.FindTypeByFullName("VF.Model.VRCFury");
                var unrelatedFeature = collision.AddComponent(vfType);
                var serialized = new SerializedObject(unrelatedFeature);
                var content = serialized.FindProperty("content");
                var unrelatedFullController = Activator.CreateInstance(
                    ASMLiteFullControllerWiring.FindTypeByFullName("VF.Model.Feature.FullController"), true);
                content.managedReferenceValue = unrelatedFullController;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                AssertCollisionIsPreserved("does not contain the expected move", 2);
                serialized.Update();
                Assert.AreEqual(unrelatedFullController.GetType(), serialized.FindProperty("content").managedReferenceValue.GetType(),
                    "Sync must not replace an unrelated VRCFury feature with MoveMenuItem.");

                content = serialized.FindProperty("content");
                content.managedReferenceValue = Activator.CreateInstance(
                    ASMLiteFullControllerWiring.FindTypeByFullName("VF.Model.Feature.MoveMenuItem"), true);
                serialized.FindProperty("content.fromPath").stringValue = "Unrelated";
                serialized.FindProperty("content.toPath").stringValue = "Tools/Unrelated";
                serialized.ApplyModifiedPropertiesWithoutUndo();
                AssertCollisionIsPreserved("does not contain the expected move", 2);
                AssertRoutingHelperPaths(avatar, "Unrelated", "Tools/Unrelated", "Unrelated MoveMenuItem must remain intact.");

                serialized.Update();
                serialized.FindProperty("content.fromPath").stringValue = "Settings Manager";
                serialized.FindProperty("content.toPath").stringValue = "Tools/Replacement";
                serialized.ApplyModifiedPropertiesWithoutUndo();
                AssertCollisionIsPreserved("does not contain the expected move", 2);
                AssertRoutingHelperPaths(avatar, "Settings Manager", "Tools/Replacement",
                    "An authored rename is not an ASM-Lite install-path move.");

                serialized.Update();
                serialized.FindProperty("content.toPath").stringValue = "Tools/Settings Manager";
                var legacyFeatures = serialized.FindProperty("config.features") ?? serialized.FindProperty("features");
                Assert.IsNotNull(legacyFeatures);
                string legacyFeaturesPath = legacyFeatures.propertyPath;
                legacyFeatures.arraySize = 1;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                AssertCollisionIsPreserved("does not contain the expected move", 2);
                serialized.Update();
                legacyFeatures = serialized.FindProperty(legacyFeaturesPath);
                Assert.AreEqual(1, legacyFeatures.arraySize, "Sync must not delete legacy feature data alongside MoveMenuItem.");
                legacyFeatures.ClearArray();
                serialized.ApplyModifiedPropertiesWithoutUndo();

                var authoredChild = new GameObject("Authored child");
                authoredChild.transform.SetParent(collision.transform, false);
                AssertCollisionIsPreserved("not a standalone", 2);
                Assert.AreSame(collision.transform, authoredChild.transform.parent);
                UnityEngine.Object.DestroyImmediate(authoredChild);

                var duplicate = UnityEngine.Object.Instantiate(collision, avatarRoot.transform);
                duplicate.name = helperName;
                duplicate.SetActive(false);
                AssertCollisionIsPreserved("more than one direct child", 3);
                Assert.AreSame(avatarRoot.transform, duplicate.transform.parent);
                AssertRoutingHelperPaths(avatar, "Settings Manager", "Tools/Settings Manager",
                    "Even a matching route must not be changed when another same-named candidate exists.");
            }
            finally
            {
                if (avatarRoot != null)
                    UnityEngine.Object.DestroyImmediate(avatarRoot);
                else if (prefabInstance != null)
                    UnityEngine.Object.DestroyImmediate(prefabInstance);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TrySyncInstallPathRouting_PrefabInstance_UnreadablePrefixFailsDespiteSuccessfulRouting(bool keepCustomPath)
        {
            var ctx = ASMLiteTestFixtures.CreateTestAvatar();
            try
            {
                UnityEngine.Object.DestroyImmediate(ctx.Comp.gameObject);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ASMLiteAssetPaths.Prefab);
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, ctx.AvDesc.transform);
                var component = instance.GetComponent<ASMLiteComponent>();
                Assert.IsTrue(PrefabUtility.IsPartOfPrefabInstance(component));
                component.useCustomInstallPath = true;
                component.customInstallPath = "Tools/PrefixFailure";
                foreach (var behavior in instance.GetComponents<MonoBehaviour>())
                {
                    if (behavior != null && behavior.GetType().FullName == "VF.Model.VRCFury")
                        UnityEngine.Object.DestroyImmediate(behavior);
                }
                var vf = ASMLiteTestFixtures.EnsureLiveFullControllerPayload(component);
                Assert.IsTrue(ASMLiteBuilder.TrySyncInstallPathRoutingWithDiagnostics(component).Success);
                AssertRoutingHelperPaths(ctx.AvDesc, "Settings Manager", "Tools/PrefixFailure/Settings Manager", "Setup");

                vf.content = new VF.Model.Feature.BrokenFullController
                {
                    controllers = new[] { ASMLiteTestFixtures.CreateFixtureFxEnrollment(component) },
                    menus = new[] { new VF.Model.Feature.MenuEntryWithoutPrefix() }
                };
                component.useCustomInstallPath = keepCustomPath;
                component.customInstallPath = "Tools/ShouldNotApply";
                Assert.AreSame(vf, ASMLiteTestFixtures.FindLiveVrcFuryComponent(instance));
                Assert.IsNull(new SerializedObject(vf).FindProperty(ASMLiteDriftProbe.MenuPrefixPath),
                    "The live payload must expose no readable prefix.");

                var result = ASMLiteBuilder.TrySyncInstallPathRoutingWithDiagnostics(component);

                Assert.IsFalse(result.Success, "An unreadable direct prefix must block routing changes.");
                Assert.AreEqual(ASMLiteDiagnosticCodes.Build.InstallPrefixSyncFailed, result.Code);
                Assert.AreEqual(ASMLiteDriftProbe.MenuPrefixPath, result.ContextPath);
                AssertRoutingHelperPaths(ctx.AvDesc, "Settings Manager", "Tools/PrefixFailure/Settings Manager",
                    "Prefix validation must leave the existing helper untouched whether updating or returning to root.");
            }
            finally
            {
                ASMLiteTestFixtures.TearDownTestAvatar(ctx.AvatarGo);
            }
        }

        [Test]
        public void SetInstallPathStateForAutomation_DisabledBranchIsDistinctFromRootSelection()
        {
            var ctx = ASMLiteTestFixtures.CreateTestAvatar();
            var window = ScriptableObject.CreateInstance<ASMLite.Editor.ASMLiteWindow>();
            try
            {
                window.SelectAvatarForAutomation(ctx.AvDesc);

                window.SetInstallPathStateForAutomation(false, "Tools/IgnoredWhenDisabled");
                var disabled = window.GetPendingCustomizationSnapshotForAutomation();

                window.SetInstallPathStateForAutomation(true, string.Empty);
                var rootSelected = window.GetPendingCustomizationSnapshotForAutomation();

                Assert.IsFalse(disabled.UseCustomInstallPath,
                    "Disabled install-path state must remain an explicit branch, not collapse into root-selected custom mode.");
                Assert.IsTrue(rootSelected.UseCustomInstallPath,
                    "Selecting the avatar root should keep custom install-path mode enabled with an empty effective path.");
                Assert.AreEqual(string.Empty, disabled.EffectiveInstallPath,
                    "Disabled install-path state should fail closed to an empty effective prefix.");
                Assert.AreEqual(string.Empty, rootSelected.EffectiveInstallPath,
                    "Root-selected custom install path should also resolve to an empty effective prefix while preserving the enabled branch.");
                Assert.AreNotEqual(disabled.UseCustomInstallPath, rootSelected.UseCustomInstallPath,
                    "The automation snapshot contract must expose the branch distinction even when both states resolve to the same effective prefix.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
                ASMLiteTestFixtures.TearDownTestAvatar(ctx?.AvatarGo);
            }
        }

        [Test]
        public void RebuildForAutomation_UsesNormalizedEffectiveInstallPath_NotRawText()
        {
            var ctx = ASMLiteTestFixtures.CreateTestAvatar();
            var window = ScriptableObject.CreateInstance<ASMLite.Editor.ASMLiteWindow>();
            try
            {
                window.SelectAvatarForAutomation(ctx.AvDesc);
                window.SetInstallPathStateForAutomation(true, " Tools/Nested ");

                window.RebuildForAutomation();

                var vf = ASMLiteTestFixtures.FindLiveVrcFuryComponent(ctx.Comp.gameObject);
                Assert.IsNotNull(vf,
                    "Rebuild should leave live FullController wiring available for install-path prefix assertions.");
                Assert.AreEqual("Tools/Nested", ASMLiteTestFixtures.ReadSerializedMenuPrefix(vf),
                    "Rebuild should serialize the normalized effective install path into FullController wiring, never the raw automation text.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
                ASMLiteTestFixtures.TearDownTestAvatar(ctx?.AvatarGo);
            }
        }

        private sealed class PackageAssetSnapshot
        {
            private readonly string _assetPath;
            private readonly bool _assetExisted;
            private readonly byte[] _assetBytes;
            private readonly byte[] _metaBytes;

            private PackageAssetSnapshot(string assetPath, bool assetExisted, byte[] assetBytes, byte[] metaBytes)
            {
                _assetPath = assetPath;
                _assetExisted = assetExisted;
                _assetBytes = assetBytes;
                _metaBytes = metaBytes;
            }

            internal static PackageAssetSnapshot Capture(string assetPath)
            {
                string fullPath = Path.GetFullPath(assetPath);
                string metaPath = fullPath + ".meta";
                bool assetExisted = File.Exists(fullPath);
                return new PackageAssetSnapshot(
                    assetPath,
                    assetExisted,
                    assetExisted ? File.ReadAllBytes(fullPath) : null,
                    File.Exists(metaPath) ? File.ReadAllBytes(metaPath) : null);
            }

            internal void Restore()
            {
                string fullPath = Path.GetFullPath(_assetPath);
                string metaPath = fullPath + ".meta";

                if (_assetExisted)
                {
                    string directory = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrWhiteSpace(directory))
                        Directory.CreateDirectory(directory);
                    File.WriteAllBytes(fullPath, _assetBytes);

                    if (_metaBytes != null)
                        File.WriteAllBytes(metaPath, _metaBytes);
                    else if (File.Exists(metaPath))
                        File.Delete(metaPath);
                }
                else
                {
                    AssetDatabase.DeleteAsset(_assetPath);
                    if (File.Exists(fullPath))
                        File.Delete(fullPath);
                    if (File.Exists(metaPath))
                        File.Delete(metaPath);
                }

                AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
            }
        }

        private static void AssertRoutingHelperPaths(
            VRC.SDK3.Avatars.Components.VRCAvatarDescriptor avatar,
            string expectedFromPath,
            string expectedToPath,
            string aid)
        {
            var routingTransform = avatar != null ? avatar.transform.Find("ASM-Lite Install Path Routing") : null;
            Assert.IsNotNull(routingTransform,
                aid + " Expected the ASM-Lite install-path routing helper object to exist on the avatar.");

            var routingVf = ASMLiteTestFixtures.FindLiveVrcFuryComponent(routingTransform.gameObject);
            Assert.IsNotNull(routingVf,
                aid + " Expected the install-path routing helper object to carry a VF.Model.VRCFury component.");

            var serializedRouting = new SerializedObject(routingVf);
            serializedRouting.Update();

            var fromPathProperty = serializedRouting.FindProperty("content.fromPath");
            var toPathProperty = serializedRouting.FindProperty("content.toPath");
            Assert.IsNotNull(fromPathProperty,
                aid + " Expected MoveMenuItem fromPath to be serialized on the routing helper.");
            Assert.IsNotNull(toPathProperty,
                aid + " Expected MoveMenuItem toPath to be serialized on the routing helper.");
            Assert.AreEqual(expectedFromPath, fromPathProperty.stringValue,
                aid + " Unexpected routing helper source path.");
            Assert.AreEqual(expectedToPath, toPathProperty.stringValue,
                aid + " Unexpected routing helper destination path.");
        }
    }
}
