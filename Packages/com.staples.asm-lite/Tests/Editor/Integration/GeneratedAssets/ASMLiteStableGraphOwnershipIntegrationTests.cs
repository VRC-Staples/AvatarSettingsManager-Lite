using System.Collections.Generic;
using System.IO;
using ASMLite.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace ASMLite.Tests.Editor
{
    [TestFixture]
    [Category("Headless")]
    public class ASMLiteStableGraphOwnershipIntegrationTests
    {
        [Test]
        public void RealRebuildAfterRename_ReusesOwnerGraph_AndAttachedReturnDeletesOnlyItsMirror()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string scenePath = AssetDatabase.GenerateUniqueAssetPath("Assets/ASMLiteOwnershipActions.unity");
            // This intentional saved scene must be the fixture's open-scene baseline.
            Assert.That(EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), scenePath), Is.True);
            var ctx = ASMLiteTestFixtures.CreateTestAvatar();
            var window = ScriptableObject.CreateInstance<ASMLiteWindow>();
            try
            {
                Object.DestroyImmediate(ctx.Comp.gameObject);
                Assert.That(EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), scenePath), Is.True);
                window.SelectAvatarForAutomation(ctx.AvDesc);
                window.AddPrefabForAutomation();
                ctx.Comp = ctx.AvDesc.GetComponentInChildren<ASMLiteComponent>(true);
                Assert.That(ctx.Comp, Is.Not.Null);
                string working = ASMLiteAssetPaths.ResolveGeneratedDirectory(ctx.Comp);
                StringAssert.StartsWith("Assets/ASM-Lite/", working);
                ctx.AvatarGo.name = "RenamedOwner";
                window.RebuildForAutomation();
                Assert.That(ASMLiteAssetPaths.ResolveGeneratedDirectory(ctx.Comp), Is.EqualTo(working));
                string generated = Path.GetDirectoryName(working).Replace('\\', '/') + "/GeneratedAssets";
                Assert.That(ctx.Comp.vendorizedGeneratedAssetsPath, Is.EqualTo(generated));
                VerifyLegacyRebuild(ctx, window, generated);
                window.ReturnToPackageManagedForAutomation();
                Assert.That(ctx.Comp.useVendorizedGeneratedAssets, Is.False);
                Assert.That(AssetDatabase.IsValidFolder(generated), Is.False);
                Assert.That(ASMLiteGeneratedAssetMirrorService.IsOwnedWorkingFolder(ctx.AvDesc, working), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(window);
                ASMLiteTestFixtures.TearDownTestAvatar(ctx.AvatarGo);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                AssetDatabase.DeleteAsset(scenePath);
            }
        }

        [Test]
        public void SavedOwner_RenameAndReload_PreservesLegacyGraphAndRejectsSameNameAvatar()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var avatarGo = new GameObject("TestAvatar");
            var avatar = avatarGo.AddComponent<VRCAvatarDescriptor>();
            string scenePath = AssetDatabase.GenerateUniqueAssetPath("Assets/ASMLiteOwnership.unity");
            string ownerFolder = null;
            GameObject other = null;
            try
            {
                Assert.That(EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), scenePath), Is.True);
                var mirror = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avatar);
                Assert.That(mirror.Success, Is.True, mirror.ToLogString());
                Assert.That(ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(mirror).Success, Is.True);
                var working = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avatar, workingAssets: true);
                Assert.That(working.Success, Is.True, working.ToLogString());
                Assert.That(ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(working).Success, Is.True);
                ownerFolder = Path.GetDirectoryName(mirror.TargetPath).Replace('\\', '/');
                string legacyFolder = Path.GetDirectoryName(ownerFolder).Replace('\\', '/') + "/BeforeRename__"
                    + Path.GetFileName(ownerFolder).Split(new[] { "__" }, System.StringSplitOptions.None)[1];
                Assert.That(AssetDatabase.MoveAsset(ownerFolder, legacyFolder), Is.Empty);
                ownerFolder = legacyFolder;
                string generated = ownerFolder + "/GeneratedAssets";
                string guid = AssetDatabase.AssetPathToGUID(generated + "/ASMLite_FX.controller");
                avatarGo.name = "AfterRename";
                Assert.That(ASMLiteGeneratedAssetMirrorService.ValidateVendorizedFolderForDelete(avatar, generated).Success, Is.True);
                Assert.That(ASMLiteGeneratedAssetMirrorService.ResolveAvatarWorkingDirectory(avatar), Is.EqualTo(ownerFolder + "/WorkingAssets"));
                Assert.That(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()), Is.True);
                string id = GlobalObjectId.GetGlobalObjectIdSlow(avatarGo).ToString();
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                Assert.That(GlobalObjectId.TryParse(id, out var parsed), Is.True);
                avatarGo = (GameObject)GlobalObjectId.GlobalObjectIdentifierToObjectSlow(parsed);
                avatar = avatarGo.GetComponent<VRCAvatarDescriptor>();
                Assert.That(ASMLiteGeneratedAssetMirrorService.ValidateVendorizedFolderForDelete(avatar, generated).Success, Is.True);
                Assert.That(ASMLiteGeneratedAssetMirrorService.IsOwnedWorkingFolder(avatar, ownerFolder + "/WorkingAssets"), Is.True);
                Assert.That(AssetDatabase.AssetPathToGUID(generated + "/ASMLite_FX.controller"), Is.EqualTo(guid));
                other = new GameObject(avatarGo.name);
                var otherAvatar = other.AddComponent<VRCAvatarDescriptor>();
                Assert.That(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()), Is.True);
                string workingDir = ownerFolder + "/WorkingAssets";
                Assert.That(ASMLiteGeneratedAssetMirrorService.ResolveAvatarWorkingDirectory(otherAvatar), Is.Not.EqualTo(workingDir));
                Assert.That(ASMLiteGeneratedAssetMirrorService.ValidateVendorizedFolderForDelete(otherAvatar, generated).Success, Is.False);

                // Promotion changes the controller path, not the GUID on the non-FX layer.
                string controllerFile = Path.GetFileName(ASMLiteAssetPaths.FXController);
                var originalLayers = avatar.baseAnimationLayers;
                var oldController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(generated + "/" + controllerFile);
                Assert.That(oldController, Is.Not.Null);
                avatar.baseAnimationLayers = new[]
                {
                    new VRCAvatarDescriptor.CustomAnimLayer
                    {
                        type = VRCAvatarDescriptor.AnimLayerType.Base,
                        isDefault = false,
                        animatorController = oldController,
                    },
                };
                var replacement = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avatar, generated);
                Assert.That(replacement.Success, Is.True, replacement.ToLogString());
                Assert.That(AssetDatabase.AssetPathToGUID(generated + "/" + controllerFile), Is.Not.EqualTo(guid));
                Assert.That(AssetDatabase.GetAssetPath(avatar.baseAnimationLayers[0].animatorController),
                    Is.EqualTo(replacement.BackupPath + "/" + controllerFile));
                Assert.That(ASMLiteLifecycleVerification.VerifyGeneratedAssetBackupsUnreferenced(
                    avatar, out _, out string deliveryConsumer, replacement), Is.False);
                Assert.That(deliveryConsumer, Is.EqualTo(avatar.gameObject.name));
                var finalization = ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(replacement);
                Assert.That(finalization.Success, Is.False, finalization.ToLogString());
                Assert.That(AssetDatabase.AssetPathToGUID(replacement.BackupPath + "/" + controllerFile), Is.EqualTo(guid));
                Assert.That(ASMLiteGeneratedAssetMirrorService.RollbackVendorizedMirror(replacement).Success, Is.True);
                Assert.That(avatar.baseAnimationLayers[0].animatorController, Is.SameAs(oldController));
                Assert.That(AssetDatabase.AssetPathToGUID(generated + "/" + controllerFile), Is.EqualTo(guid));

                // A saved owner scene may still need the old GUID if the live retarget is discarded.
                Assert.That(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()), Is.True);
                replacement = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avatar, generated);
                Assert.That(replacement.Success, Is.True, replacement.ToLogString());
                avatar.baseAnimationLayers = originalLayers;
                EditorUtility.SetDirty(avatar);
                Assert.That(ASMLiteLifecycleVerification.VerifyGeneratedAssetBackupsUnreferenced(
                    avatar, out string savedOwnerFailure, out _, replacement), Is.True, savedOwnerFailure);
                finalization = ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(replacement);
                Assert.That(finalization.Success, Is.True, finalization.ToLogString());
                Assert.That(AssetDatabase.AssetPathToGUID(replacement.BackupPath + "/" + controllerFile), Is.EqualTo(guid));
                Assert.That(EditorSceneManager.SaveScene(SceneManager.GetActiveScene()), Is.True);
                Assert.That(ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(replacement).Success, Is.True);
                Assert.That(AssetDatabase.IsValidFolder(replacement.BackupPath), Is.False);

                string parametersFile = Path.GetFileName(ASMLiteAssetPaths.ExprParams);
                string workingParametersGuid = AssetDatabase.AssetPathToGUID(workingDir + "/" + parametersFile);
                otherAvatar.expressionParameters = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(workingDir + "/" + parametersFile);
                Assert.That(otherAvatar.expressionParameters, Is.Not.Null);
                var workingReplacement = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avatar, workingDir, workingAssets: true);
                Assert.That(workingReplacement.Success, Is.True, workingReplacement.ToLogString());
                finalization = ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(workingReplacement);
                Assert.That(finalization.Success, Is.False, finalization.ToLogString());
                Assert.That(AssetDatabase.GetAssetPath(otherAvatar.expressionParameters), Is.EqualTo(workingReplacement.BackupPath + "/" + parametersFile));
                Assert.That(AssetDatabase.AssetPathToGUID(workingReplacement.BackupPath + "/" + parametersFile), Is.EqualTo(workingParametersGuid));
                Assert.That(ASMLiteGeneratedAssetMirrorService.RollbackVendorizedMirror(workingReplacement).Success, Is.True);
                Assert.That(AssetDatabase.GetAssetPath(otherAvatar.expressionParameters), Is.EqualTo(workingDir + "/" + parametersFile));
                otherAvatar.expressionParameters = null;

                var deletion = ASMLiteGeneratedAssetMirrorService.BackupVendorizedFolderForDelete(avatar, generated);
                Assert.That(deletion.Success, Is.True, deletion.ToLogString());
                Assert.That(ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedFolderDelete(avatar, deletion).Success, Is.True);
                Assert.That(AssetDatabase.IsValidFolder(generated), Is.False);
                Directory.CreateDirectory(Path.GetFullPath(generated));
                File.WriteAllText(Path.GetFullPath(generated + "/unrelated.txt"), "not a generated payload");
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                Assert.That(ASMLiteGeneratedAssetMirrorService.ValidateVendorizedFolderForDelete(avatar, generated).Success, Is.False);
            }
            finally
            {
                if (other != null) Object.DestroyImmediate(other);
                if (ownerFolder != null) AssetDatabase.DeleteAsset(ownerFolder);
                if (avatarGo != null) Object.DestroyImmediate(avatarGo);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                AssetDatabase.DeleteAsset(scenePath);
            }
        }

        [Test]
        public void UnsavedOwner_FirstSave_ReusesGraphInSession_CloneCannotClaimIt()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Scene baselineScene = SceneManager.GetActiveScene();
            string baselinePath = AssetDatabase.GenerateUniqueAssetPath("Assets/ASMLiteOwnershipOuter.unity");
            AsmLiteTestContext ctx = null;
            Scene ownershipScene = default;
            string scenePath = AssetDatabase.GenerateUniqueAssetPath("Assets/ASMLiteOwnershipTransition.unity");
            string ownerFolder = null;
            GameObject clone = null;
            try
            {
                // Unity cannot open an additive scene beside an unsaved untitled scene.
                // Capture the saved outer scene, then test first-save in the unsaved inner scene.
                Assert.That(EditorSceneManager.SaveScene(baselineScene, baselinePath), Is.True);
                ctx = ASMLiteTestFixtures.CreateTestAvatar();
                ownershipScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                // Unity returns false when the requested scene is already active.
                SceneManager.SetActiveScene(ownershipScene);
                Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(ownershipScene));
                SceneManager.MoveGameObjectToScene(ctx.AvatarGo, ownershipScene);
                Assert.That(ownershipScene.path, Is.Empty, "Graph generation must precede the inner scene's first save.");
                var graph = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(ctx.AvDesc, workingAssets: true);
                if (!string.IsNullOrEmpty(graph.TargetPath)) ownerFolder = Path.GetDirectoryName(graph.TargetPath).Replace('\\', '/');
                Assert.That(graph.Success, Is.True, graph.ToLogString());
                Assert.That(ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(graph).Success, Is.True);
                ctx.AvatarGo.name = "RenamedUnsaved";
                Assert.That(ASMLiteGeneratedAssetMirrorService.ResolveAvatarWorkingDirectory(ctx.AvDesc), Is.EqualTo(graph.TargetPath));
                Assert.That(EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), scenePath), Is.True);
                Assert.That(ctx.AvatarGo.scene.path, Is.EqualTo(scenePath));
                Assert.That(ASMLiteGeneratedAssetMirrorService.ResolveAvatarWorkingDirectory(ctx.AvDesc), Is.EqualTo(graph.TargetPath));
                Assert.That(ASMLiteGeneratedAssetMirrorService.IsOwnedWorkingFolder(ctx.AvDesc, graph.TargetPath), Is.True);
                clone = Object.Instantiate(ctx.AvatarGo);
                var cloneAvatar = clone.GetComponent<VRCAvatarDescriptor>();
                Assert.That(ASMLiteGeneratedAssetMirrorService.ResolveAvatarWorkingDirectory(cloneAvatar), Is.Not.EqualTo(graph.TargetPath));
                Assert.That(ASMLiteGeneratedAssetMirrorService.IsOwnedWorkingFolder(cloneAvatar, graph.TargetPath), Is.False);
            }
            finally
            {
                try
                {
                    if (clone != null) Object.DestroyImmediate(clone);
                    if (ownerFolder != null) AssetDatabase.DeleteAsset(ownerFolder);
                }
                finally
                {
                    try
                    {
                        // Restore only this test's scene transition before the common leak check.
                        if (ctx?.AvatarGo != null) SceneManager.MoveGameObjectToScene(ctx.AvatarGo, baselineScene);
                        SceneManager.SetActiveScene(baselineScene);
                        Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(baselineScene));
                        if (ownershipScene.IsValid() && ownershipScene.isLoaded)
                            Assert.That(EditorSceneManager.CloseScene(ownershipScene, true), Is.True);
                    }
                    finally
                    {
                        try
                        {
                            if (ctx != null) ASMLiteTestFixtures.TearDownTestAvatar(ctx.AvatarGo);
                        }
                        finally
                        {
                            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                            AssetDatabase.DeleteAsset(scenePath);
                            AssetDatabase.DeleteAsset(baselinePath);
                        }
                    }
                }
            }
        }

        [Test]
        public void BatchRetirement_PreservesSavedOwnerAndReferencedSibling_ThenDeletesAfterOwnerSave()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string scenePath = AssetDatabase.GenerateUniqueAssetPath("Assets/ASMLiteBatchSavedOwner.unity");
            var avatarGo = new GameObject("BatchSavedOwner");
            var avatar = avatarGo.AddComponent<VRCAvatarDescriptor>();
            string ownerFolder = null;
            try
            {
                Assert.That(EditorSceneManager.SaveScene(scene, scenePath), Is.True);
                var original = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avatar);
                Assert.That(original.Success, Is.True, original.ToLogString());
                ownerFolder = Path.GetDirectoryName(original.TargetPath).Replace('\\', '/');
                var originalWorking = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avatar, workingAssets: true);
                Assert.That(originalWorking.Success, Is.True, originalWorking.ToLogString());

                string parametersFile = Path.GetFileName(ASMLiteAssetPaths.ExprParams);
                var savedParameters = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(original.TargetPath + "/" + parametersFile);
                Assert.That(savedParameters, Is.Not.Null);
                avatar.expressionParameters = savedParameters;
                Assert.That(EditorSceneManager.SaveScene(scene), Is.True);

                var delivery = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avatar);
                var working = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avatar, workingAssets: true);
                Assert.That(delivery.Success, Is.True, delivery.ToLogString());
                Assert.That(working.Success, Is.True, working.ToLogString());
                avatar.expressionParameters = null;
                EditorSceneManager.MarkSceneDirty(scene);

                string menuFile = Path.GetFileName(ASMLiteAssetPaths.Menu);
                string deliveryMenuPath = delivery.BackupPath + "/" + menuFile;
                var deliveryMenu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(deliveryMenuPath);
                var workingMenu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(working.BackupPath + "/" + menuFile);
                Assert.That(deliveryMenu, Is.Not.Null);
                Assert.That(workingMenu, Is.Not.Null);
                deliveryMenu.controls[0].subMenu = workingMenu;
                EditorUtility.SetDirty(deliveryMenu);
                AssetDatabase.SaveAssetIfDirty(deliveryMenu);
                AssetDatabase.ImportAsset(deliveryMenuPath, ImportAssetOptions.ForceSynchronousImport);
                Assert.That(ASMLiteLifecycleVerification.VerifyGeneratedAssetBackupsUnreferenced(
                    avatar, out string verificationMessage, out _, delivery, working), Is.True, verificationMessage);

                var retained = ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirrors(avatar, delivery, working);
                Assert.That(retained.First.Success, Is.True, retained.First.ToLogString());
                Assert.That(retained.Second.Success, Is.False, retained.Second.ToLogString());
                Assert.That(retained.Second.ContextPath, Is.EqualTo(deliveryMenuPath));
                Assert.That(AssetDatabase.GetAssetPath(savedParameters), Is.EqualTo(delivery.BackupPath + "/" + parametersFile));
                Assert.That(AssetDatabase.GetAssetPath(AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(deliveryMenuPath).controls[0].subMenu),
                    Is.EqualTo(working.BackupPath + "/" + menuFile));

                Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
                var deleted = ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirrors(avatar, delivery, working);
                Assert.That(deleted.First.Success, Is.True, deleted.First.ToLogString());
                Assert.That(deleted.Second.Success, Is.True, deleted.Second.ToLogString());
                Assert.That(AssetDatabase.IsValidFolder(delivery.BackupPath), Is.False);
                Assert.That(AssetDatabase.IsValidFolder(working.BackupPath), Is.False);
                Assert.That(AssetDatabase.IsValidFolder(delivery.TargetPath), Is.True);
                Assert.That(AssetDatabase.IsValidFolder(working.TargetPath), Is.True);
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                AssetDatabase.DeleteAsset(scenePath);
                if (ownerFolder != null) AssetDatabase.DeleteAsset(ownerFolder);
            }
        }

        [Test]
        public void BatchRetirement_RechecksPersistedExternalUseAfterTransactionVerification()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string scenePath = AssetDatabase.GenerateUniqueAssetPath("Assets/ASMLiteBatchExternalConsumer.unity");
            string consumerPath = AssetDatabase.GenerateUniqueAssetPath("Assets/ASMLiteBatchExternalConsumer.asset");
            var avatar = new GameObject("BatchExternalConsumer").AddComponent<VRCAvatarDescriptor>();
            string ownerFolder = null;
            try
            {
                Assert.That(EditorSceneManager.SaveScene(scene, scenePath), Is.True);
                var original = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avatar);
                Assert.That(original.Success, Is.True, original.ToLogString());
                ownerFolder = Path.GetDirectoryName(original.TargetPath).Replace('\\', '/');
                var originalWorking = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avatar, workingAssets: true);
                Assert.That(originalWorking.Success, Is.True, originalWorking.ToLogString());
                var delivery = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avatar);
                var working = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(avatar, workingAssets: true);
                Assert.That(delivery.Success, Is.True, delivery.ToLogString());
                Assert.That(working.Success, Is.True, working.ToLogString());
                Assert.That(ASMLiteLifecycleVerification.VerifyGeneratedAssetBackupsUnreferenced(
                    avatar, out string verificationMessage, out _, delivery, working), Is.True, verificationMessage);

                var referenced = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(working.BackupPath + "/" + Path.GetFileName(ASMLiteAssetPaths.Menu));
                Assert.That(referenced, Is.Not.Null);
                var consumer = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
                consumer.controls = new List<VRCExpressionsMenu.Control>
                {
                    new VRCExpressionsMenu.Control { type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = referenced },
                };
                AssetDatabase.CreateAsset(consumer, consumerPath);

                var finalized = ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirrors(avatar, delivery, working);
                Assert.That(finalized.First.Success, Is.True, finalized.First.ToLogString());
                Assert.That(finalized.Second.Success, Is.False, finalized.Second.ToLogString());
                Assert.That(finalized.Second.ContextPath, Is.EqualTo(consumerPath));
                Assert.That(AssetDatabase.IsValidFolder(delivery.BackupPath), Is.False);
                Assert.That(AssetDatabase.GetAssetPath(consumer.controls[0].subMenu), Does.StartWith(working.BackupPath + "/"));
                Assert.That(AssetDatabase.DeleteAsset(consumerPath), Is.True);
                Assert.That(ASMLiteGeneratedAssetMirrorService.FinalizeVendorizedMirror(working).Success, Is.True);
                Assert.That(AssetDatabase.IsValidFolder(working.BackupPath), Is.False);
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                AssetDatabase.DeleteAsset(consumerPath);
                AssetDatabase.DeleteAsset(scenePath);
                if (ownerFolder != null) AssetDatabase.DeleteAsset(ownerFolder);
            }
        }

        private static void VerifyLegacyRebuild(AsmLiteTestContext ctx, ASMLiteWindow window, string generated)
        {
            Assert.That(ASMLiteGeneratedAssetMirrorService.ValidateVendorizedFolderForDelete(ctx.AvDesc, generated).Success, Is.True);
            foreach (string guid in AssetDatabase.FindAssets("t:VRCExpressionsMenu", new[] { generated }))
            {
                var menu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(AssetDatabase.GUIDToAssetPath(guid));
                foreach (var control in menu.controls)
                {
                    if (control.subMenu == null) continue;
                    string file = Path.GetFileName(AssetDatabase.GetAssetPath(control.subMenu));
                    control.subMenu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(ASMLiteAssetPaths.GeneratedDir + "/" + file);
                    Assert.That(control.subMenu, Is.Not.Null);
                }
                EditorUtility.SetDirty(menu);
                AssetDatabase.SaveAssetIfDirty(menu);
            }

            var oldMenu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(generated + "/ASMLite_Menu.asset");
            var original = oldMenu.controls[0].subMenu;
            Assert.That(ASMLiteGeneratedAssetMirrorService.ValidateVendorizedFolderForDelete(ctx.AvDesc, generated).Success, Is.False);
            Assert.That(ASMLiteFullControllerWiring.TryCaptureLiveFullControllerReferenceSnapshot(
                ctx.Comp, "legacy upgrade", out var links).Success, Is.True);
            oldMenu.controls[0].subMenu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(ASMLiteAssetPaths.Menu);
            var refused = ASMLiteGeneratedAssetMirrorService.StageVendorizedMirror(ctx.AvDesc,
                ASMLiteAssetPaths.ResolveGeneratedDirectory(ctx.Comp), rebuildSource: links);
            Assert.That(refused.Success, Is.False, "A different package menu is not the historical presets edge.");
            Assert.That(AssetDatabase.GetAssetPath(oldMenu), Is.EqualTo(generated + "/ASMLite_Menu.asset"));
            oldMenu.controls[0].subMenu = original;
            window.RebuildForAutomation();
            string backup = AssetDatabase.GetAssetPath(oldMenu);
            StringAssert.Contains("/GeneratedAssets__legacy__", backup);
            Assert.That(oldMenu.controls[0].subMenu, Is.SameAs(original));
            var updated = ASMLiteTestFixtures.ReadGeneratedAsset<VRCExpressionsMenu>(ctx.Comp, ASMLiteDriftProbe.MenuObjectRefPath);
            Assert.That(AssetDatabase.GetAssetPath(updated.controls[0].subMenu), Is.EqualTo(generated + "/ASMLite_Presets_Menu.asset"));
            Assert.That(ASMLiteGeneratedAssetMirrorService.ValidateVendorizedFolderForDelete(ctx.AvDesc, generated).Success, Is.True);
            AssetDatabase.DeleteAsset(Path.GetDirectoryName(backup).Replace('\\', '/'));
        }
    }
}
