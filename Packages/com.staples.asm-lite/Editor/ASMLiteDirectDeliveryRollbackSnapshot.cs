using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace ASMLite.Editor
{
    internal sealed class ASMLiteDirectDeliveryRollbackSnapshot : IDisposable
    {
        private readonly VRCExpressionParameters _expressionParametersAsset;
        private readonly VRCExpressionParameters _expressionParametersClone;
        private readonly VRCExpressionsMenu _expressionsMenuAsset;
        private readonly Dictionary<VRCExpressionsMenu, VRCExpressionsMenu> _menuClones = new Dictionary<VRCExpressionsMenu, VRCExpressionsMenu>();
        private Dictionary<string, VRCExpressionsMenu> _createdMenus;
        private readonly AnimatorController _fxControllerAsset;
        private readonly AnimatorController _fxControllerClone;
        private readonly VRCAvatarDescriptor.CustomAnimLayer[] _baseLayers;
        private bool _disposed;

        private ASMLiteDirectDeliveryRollbackSnapshot(VRCAvatarDescriptor avatar)
        {
            DetachedBaselineState = ASMLiteInstallationStateService.Resolve(avatar, null);
            _expressionParametersAsset = avatar != null ? avatar.expressionParameters : null;
            _expressionParametersClone = CloneForRollback(_expressionParametersAsset);
            _expressionsMenuAsset = avatar != null ? avatar.expressionsMenu : null;
            var menus = new Stack<VRCExpressionsMenu>();
            if (_expressionsMenuAsset != null)
                menus.Push(_expressionsMenuAsset);
            while (menus.Count != 0)
            {
                var menu = menus.Pop();
                if (menu == null || _menuClones.ContainsKey(menu))
                    continue;
                _menuClones.Add(menu, CloneForRollback(menu));
                foreach (var control in menu.controls ?? new List<VRCExpressionsMenu.Control>())
                    if (control?.subMenu != null)
                        menus.Push(control.subMenu);
            }
            // Retargeting rewrites any matching base layer. Only FX is edited in place.
            if (avatar != null && avatar.baseAnimationLayers != null)
                _baseLayers = (VRCAvatarDescriptor.CustomAnimLayer[])avatar.baseAnimationLayers.Clone();
            int fxIndex = FindFxLayerIndex(avatar);
            if (fxIndex >= 0)
            {
                _fxControllerAsset = _baseLayers[fxIndex].animatorController as AnimatorController;
                _fxControllerClone = CloneForRollback(_fxControllerAsset);
            }
        }

        internal static ASMLiteDirectDeliveryRollbackSnapshot Capture(VRCAvatarDescriptor avatar)
        {
            return new ASMLiteDirectDeliveryRollbackSnapshot(avatar);
        }

        internal ASMLiteInstallationState DetachedBaselineState { get; }

        // The FullController graph need not be reachable from the descriptor.
        // Capture each actual write target, including previously unlinked slots.
        internal void CaptureMenu(VRCExpressionsMenu menu)
        {
            if (menu != null && EditorUtility.IsPersistent(menu) && !_menuClones.ContainsKey(menu))
                _menuClones.Add(menu, CloneForRollback(menu));
        }

        internal void RecordCreatedMenu(string path, VRCExpressionsMenu menu)
        {
            _createdMenus ??= new Dictionary<string, VRCExpressionsMenu>(StringComparer.Ordinal);
            _createdMenus.Add(path, menu);
        }

        internal bool TryRestore(VRCAvatarDescriptor avatar, out string failureContext, out string failureRemediation)
        {
            failureContext = string.Empty;
            failureRemediation = string.Empty;
            if (avatar == null)
            {
                failureContext = "avatar";
                failureRemediation = "Capture a valid direct-delivery rollback snapshot before attempting detach rollback.";
                return false;
            }

            try
            {
                Restore(avatar);
                return true;
            }
            catch (Exception ex)
            {
                failureContext = ex.GetType().Name;
                failureRemediation = ex.Message;
                return false;
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            if (_expressionParametersClone != null)
                UnityEngine.Object.DestroyImmediate(_expressionParametersClone);
            foreach (var clone in _menuClones.Values)
                if (clone != null)
                    UnityEngine.Object.DestroyImmediate(clone);
            if (_fxControllerClone != null)
                UnityEngine.Object.DestroyImmediate(_fxControllerClone);
        }

        private void Restore(VRCAvatarDescriptor avatar)
        {
            if ((_expressionParametersClone != null && _expressionParametersAsset == null)
                || (_fxControllerClone != null && _fxControllerAsset == null))
                throw new InvalidOperationException("A captured parameter or FX asset is missing; restore its original identity before rollback.");

            if (_expressionParametersAsset != null && _expressionParametersClone != null)
            {
                var hideFlags = _expressionParametersAsset.hideFlags;
                EditorUtility.CopySerialized(_expressionParametersClone, _expressionParametersAsset);
                _expressionParametersAsset.hideFlags = hideFlags;
                EditorUtility.SetDirty(_expressionParametersAsset);
            }
            avatar.expressionParameters = _expressionParametersAsset;

            foreach (var menu in _menuClones)
            {
                if (menu.Key == null)
                    throw new InvalidOperationException("A captured submenu was deleted; its original identity must be restored before rollback.");
                var hideFlags = menu.Key.hideFlags;
                EditorUtility.CopySerialized(menu.Value, menu.Key);
                menu.Key.hideFlags = hideFlags;
                EditorUtility.SetDirty(menu.Key);
            }
            avatar.expressionsMenu = _expressionsMenuAsset;

            if (_fxControllerAsset != null && _fxControllerClone != null)
            {
                var hideFlags = _fxControllerAsset.hideFlags;
                EditorUtility.CopySerialized(_fxControllerClone, _fxControllerAsset);
                _fxControllerAsset.hideFlags = hideFlags;
                EditorUtility.SetDirty(_fxControllerAsset);
            }

            if (_baseLayers == null)
                avatar.baseAnimationLayers = null;
            else if (avatar.baseAnimationLayers?.Length == _baseLayers.Length)
                Array.Copy(_baseLayers, avatar.baseAnimationLayers, _baseLayers.Length);
            else
                avatar.baseAnimationLayers = (VRCAvatarDescriptor.CustomAnimLayer[])_baseLayers.Clone();

            EditorUtility.SetDirty(avatar);
            AssetDatabase.SaveAssets();
            if (_createdMenus != null)
            {
                foreach (var created in _createdMenus)
                {
                    if (created.Value == null || AssetDatabase.LoadMainAssetAtPath(created.Key) != created.Value
                        || !AssetDatabase.DeleteAsset(created.Key))
                        throw new InvalidOperationException("Cannot safely undo menu creation at " + created.Key);
                }
                _createdMenus.Clear();
            }
            AssetDatabase.Refresh();
        }

        private static T CloneForRollback<T>(T source)
            where T : UnityEngine.Object
        {
            if (source == null)
                return null;

            var clone = UnityEngine.Object.Instantiate(source);
            clone.name = source.name;
            clone.hideFlags = HideFlags.HideAndDontSave;
            return clone;
        }

        private static int FindFxLayerIndex(VRCAvatarDescriptor avatar)
        {
            if (avatar == null || avatar.baseAnimationLayers == null)
                return -1;

            for (int i = 0; i < avatar.baseAnimationLayers.Length; i++)
            {
                if (avatar.baseAnimationLayers[i].type == VRCAvatarDescriptor.AnimLayerType.FX)
                    return i;
            }

            return -1;
        }
    }
}
