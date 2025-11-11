using System.Diagnostics;
using System.Collections.Specialized;
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;
using VRC.Dynamics;
using EUI = FZTools.EditorUtils.UI;
using ELayout = FZTools.EditorUtils.Layout;
using static FZTools.AvatarUtils;

using nadena.dev.modular_avatar.core;
using nadena.dev.modular_avatar.core.editor;

namespace FZTools
{
    public class FZFaceFxSeparator : EditorWindow
    {
        [SerializeField] GameObject targetAvatar = null;
        VRCAvatarDescriptor AvatarDescriptor => targetAvatar != null ? targetAvatar.GetComponent<VRCAvatarDescriptor>() : null;
        string TargetAvatarName => targetAvatar?.gameObject?.name;
        string OutputDir => $"{AssetUtils.OutputRootPath(TargetAvatarName)}/FaceFxSeparator";
        Vector2 scrollPos;
        int selectedLNI = 0;

        [SerializeField] List<string> copyingLayerNames = new List<string>();
        List<string> layerNames = new List<string>();


        [MenuItem("FZTools/FaceFxSeparator(β)")]
        private static void OpenWindow()
        {
            var window = GetWindow<FZFaceFxSeparator>();
            window.titleContent = new GUIContent("FaceFxSeparator(β)");
        }

        private void OnGUI()
        {
            ELayout.Horizontal(() =>
            {
                EUI.Space();
                ELayout.Vertical(() =>
                {
                    EUI.Space(2);
                    EUI.Label("Target Avatar");
                    EUI.ChangeCheck(
                        () => EUI.ObjectField<GameObject>(ref targetAvatar),
                        () =>
                        {
                            copyingLayerNames.Clear();
                            layerNames.Clear();
                            CreateCopyingLayerList();
                        });
                    EUI.Space();

                    EUI.Popup(ref selectedLNI, layerNames.ToArray());
                    EUI.Button("追加", AddCopyingLayer);
                    EUI.Button("削除", RemoveCopyingLayer);
                    EUI.Space();

                    if (copyingLayerNames.Count > 0)
                    {
                        using (new EditorGUI.DisabledScope(true))
                        {
                            ELayout.Scroll(ref scrollPos, () =>
                                {
                                    EUI.Space(2);
                                    var serializedObject = new SerializedObject(this);
                                    serializedObject.Update();
                                    EditorGUILayout.PropertyField(serializedObject.FindProperty("copyingLayerNames"), true);
                                    serializedObject.ApplyModifiedProperties();
                                });
                            EUI.Space(2);
                        }
                    }

                    EUI.Space(2);
                    EUI.Button("分離", Separate);
                    EUI.Space(2);
                });
                EUI.Space();
            });

        }

        private void CreateCopyingLayerList()
        {
            // FXレイヤーを取得し、GestureLeft/RightやContactReceiverで使用されているパラメータを参照しているレイヤーを抽出
            // また、レイヤー名にface, facial, 表情が含まれる場合も抽出する
            // ContactReceiverは表情を動かす際に使用されることが多いため抽出
            if (targetAvatar == null) return;
            if (AvatarDescriptor == null) return;

            var fxLayerAnimatorController = AvatarDescriptor.baseAnimationLayers
                                                .FirstOrDefault(item => item.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as AnimatorController;
            if (fxLayerAnimatorController == null) return;

            List<string> paramNames = new List<string> { "GestureLeft", "GestureRight" };
            var contacts = targetAvatar.GetComponentsInChildren<ContactReceiver>(true);
            contacts.ToList().ForEach(contact =>
            {
                var paramName = contact.parameter;
                if (!string.IsNullOrEmpty(paramName) && !paramNames.Contains(paramName))
                {
                    paramNames.Add(paramName);
                }
            });

            AnimatorControllerLayer[] layers = fxLayerAnimatorController.layers;
            layerNames = layers.Select(l => l.name).ToList();
            foreach (var layer in layers)
            {
                if (new List<string> { "face", "facial", "表情" }.Any(n => layer.name.ToLower().Contains(n)))
                {
                    if (!copyingLayerNames.Contains(layer.name))
                    {
                        copyingLayerNames.Add(layer.name);
                    }
                    continue;
                }

                // レイヤー内のトランジションをチェックして、パラメータ名が含まれているか確認
                // Entry, AnyState, Exit, Statesのすべてを確認する
                AnimatorStateMachine stateMachine = layer.stateMachine;
                AnimatorTransition[] entryTransitions = stateMachine.entryTransitions;
                AnimatorStateTransition[] anyStateTransitions = stateMachine.anyStateTransitions;
                AnimatorTransition[] exitTransitions = stateMachine.GetStateMachineTransitions(stateMachine);
                AnimatorStateTransition[] statesTransitions = stateMachine.states.Select(s => s.state.transitions).SelectMany(t => t).ToArray();

                bool hasFaceAnimLayer = HasGestureTransitons(entryTransitions, paramNames) ||
                                        HasGestureTransitons(anyStateTransitions, paramNames) ||
                                        HasGestureTransitons(exitTransitions, paramNames) ||
                                        HasGestureTransitons(statesTransitions, paramNames);
                if (hasFaceAnimLayer && !copyingLayerNames.Contains(layer.name))
                {
                    copyingLayerNames.Add(layer.name);
                }
            }

            UnityEngine.Debug.Log($"{string.Join(", ", copyingLayerNames)}");
        }

        private bool HasGestureTransitons(AnimatorTransitionBase[] transitions, List<string> paramNames)
        {
            if (transitions.Length == 0) return false;
            if (paramNames.Count == 0) return false;

            foreach (var transition in transitions)
            {
                var conditions = transition.conditions;
                foreach (var condition in conditions)
                {
                    if (paramNames.Contains(condition.parameter))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private void AddCopyingLayer()
        {
            if (layerNames.Count == 0) return;
            var layerName = layerNames[selectedLNI];
            if (!copyingLayerNames.Contains(layerName))
            {
                copyingLayerNames.Add(layerName);
            }
        }

        private void RemoveCopyingLayer()
        {
            if (layerNames.Count == 0) return;
            var layerName = layerNames[selectedLNI];
            if (copyingLayerNames.Contains(layerName))
            {
                copyingLayerNames.Remove(layerName);
            }
        }

        public void Separate()
        {
            AssetUtils.CreateDirectoryRecursive(OutputDir);
            var controllerFilePath = $"{OutputDir}/{TargetAvatarName}_FacialFX.controller";
            CreateAnimatorController(controllerFilePath);

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerFilePath);
            CopyingAnimatorLayers(controller);
            SetMergeAnimator(targetAvatar, controller);
        }

        private void CreateAnimatorController(string outputFilePath)
        {
            // 空のAnimatorControllerを作成
            var controller = AnimatorController.CreateAnimatorControllerAtPath(outputFilePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            while (!AssetDatabase.Contains(controller))
            {
                UnityEngine.Debug.LogWarning("wait");
            }
        }
        private void CopyingAnimatorLayers(AnimatorController targetController)
        {
            // 複製対象リストにある名前のレイヤーをコピー
            var fxLayerAnimatorController = AvatarDescriptor.baseAnimationLayers
                                                .FirstOrDefault(item => item.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as AnimatorController;
            if (fxLayerAnimatorController == null) return;

            // 非破壊でやろうぜの精神
            // アバターに設定されたFXのコピーを作成
            var controllerFilePath = $"{OutputDir}/{TargetAvatarName}_FacialFX_sourceCopy.controller";
            AnimatorController.CreateAnimatorControllerAtPath(controllerFilePath);
            var sourceController = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerFilePath);
            sourceController.layers = fxLayerAnimatorController.layers;
            sourceController.parameters = fxLayerAnimatorController.parameters;
            // コピーしたControllerをアバターにセット
            var fx = AvatarDescriptor.baseAnimationLayers.First(item => item.type == VRCAvatarDescriptor.AnimLayerType.FX);
            AvatarDescriptor.baseAnimationLayers[AvatarDescriptor.baseAnimationLayers.ToList().IndexOf(fx)].animatorController = sourceController;


            // 必要なParam/LayerのみtargetControllerにコピー
            sourceController.parameters.ToList().ForEach(p =>
            {
                targetController.AddParameter(p);
            });

            var layers = sourceController.layers;
            layers.ToList().ForEach(layer =>
            {
                if (!copyingLayerNames.Contains(layer.name)) return;
                targetController.AddLayer(layer);
                layer.defaultWeight = 0f;
            });
            sourceController.layers = layers;

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private void SetMergeAnimator(GameObject avatar, AnimatorController facialFxController)
        {
            // MA Merge Animatorをprefabの子に追加
            GameObject mergeAnimatorObject = new GameObject("FaceFx");
            mergeAnimatorObject.transform.SetParent(avatar.transform);

            var mergeAnimator = mergeAnimatorObject.AddComponent<ModularAvatarMergeAnimator>();
            mergeAnimator.animator = facialFxController;
            mergeAnimator.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
            mergeAnimator.pathMode = MergeAnimatorPathMode.Absolute;
            mergeAnimator.mergeAnimatorMode = MergeAnimatorMode.Append;

            var prefabOutputRootPath = $"{OutputDir}";
            AssetUtils.CreateDirectoryRecursive(prefabOutputRootPath);
            PrefabUtility.SaveAsPrefabAssetAndConnect(mergeAnimatorObject, $"{prefabOutputRootPath}/{TargetAvatarName}_FacialFX.prefab", InteractionMode.AutomatedAction);
        }
    }
}