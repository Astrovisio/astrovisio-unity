/*
 * Astrovisio - Astrophysical Data Visualization Tool
 * Copyright (C) 2024-2025 Alkemy, Metaverso
 *
 * This file is part of the Astrovisio project.
 *
 * Astrovisio is free software: you can redistribute it and/or modify it under the terms 
 * of the GNU Lesser General Public License (LGPL) as published by the Free Software 
 * Foundation, either version 3 of the License, or (at your option) any later version.
 *
 * Astrovisio is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; 
 * without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR 
 * PURPOSE. See the GNU Lesser General Public License for more details.
 *
 * You should have received a copy of the GNU Lesser General Public License along with 
 * Astrovisio in the LICENSE file. If not, see <https://www.gnu.org/licenses/>.
 *
 */

using System;
using System.Text;
using CatalogData;
using UnityEngine;
using UnityEngine.UIElements;

namespace Astrovisio
{

    public class InspectorSettingController
    {

        // === Dependencies ===
        public VisualElement Root { get; }

        private VisualElement bodyContainer;
        private VisualElement skeletonContainer;

        // private Toggle inspectorToggle;
        private Button sphereButton;
        private Button cubeButton;
        private Label sizeLabel;
        private FloatField sizeInputFloatField;
        private DropdownField mediaDropdownField;
        private Button processButton;
        private Toggle isolateSelectionToggle;
        private ScrollView inspectorInfoScrollView;
        private TextField dataInfoTextField;
        private Button copyButton;

        // === Local ===
        private KDTreeComponent _subscribedKDTree;
        private bool selectionState = false;
        private SelectionMode selectionMode = SelectionMode.Sphere;
        private float defaultSelectionSize = 0.05f;
        private float selectionSize;
        private AggregationMode aggregationMode = AggregationMode.Average;


        public InspectorSettingController(VisualElement root)
        {
            Root = root;

            RenderManager.Instance.OnFileRenderStart += OnFileRenderStart;
            RenderManager.Instance.OnFileRenderEnd += OnFileRenderEnd;

            Init();

            // Built while a dataset is on screen (the XR panel opens then): start from it.
            TryHookToCurrentKDTree();
            if (_subscribedKDTree != null)
            {
                SetBodyVisible(_subscribedKDTree.IsReady);
            }
        }

        public void Dispose()
        {
            RenderManager.Instance.OnFileRenderStart -= OnFileRenderStart;
            RenderManager.Instance.OnFileRenderEnd -= OnFileRenderEnd;
            Unhook();
        }

        private void Init()
        {
            bodyContainer = Root.Q<VisualElement>("BodyContainer");
            skeletonContainer = Root.Q<VisualElement>("SkeletonContainer");
            skeletonContainer.ColorPulseForever(
                new Color(0x5e / 255f, 0x5e / 255f, 0x5e / 255f, 1f),
                new Color(0x9b / 255f, 0x9b / 255f, 0x9b / 255f, 1f),
                3f
            );

            // inspectorToggle = Root.Q<VisualElement>("InspectorToggle").Q<Toggle>("CheckboxRoot");
            sphereButton = Root.Q<Button>("SphereButton");
            cubeButton = Root.Q<Button>("CubeButton");
            sizeLabel = Root.Q<VisualElement>("SizeContainer")?.Q<Label>("Title");
            sizeInputFloatField = Root.Q<FloatField>("SizeInputFloatField");
            mediaDropdownField = Root.Q<VisualElement>("MediaDropdown").Q<DropdownField>("DropdownField");
            processButton = Root.Q<Button>("ProcessButton");
            isolateSelectionToggle = Root.Q<VisualElement>("IsolateContainer")?.Q<Toggle>();
            inspectorInfoScrollView = Root.Q<ScrollView>("DataInspectorScollView");
            dataInfoTextField = inspectorInfoScrollView.Q<TextField>("DataInfoTextField");
            copyButton = Root.Q<Button>("CopyButton");

            processButton.clicked += async () =>
            {
                processButton.SetEnabled(false);
                processButton.text = "Processing...";

                // Null when no selection ran (one already running, trees not built yet, or
                // the dataset went away meanwhile): OnSelectionPerformed, which restores the
                // button, is not called.
                if (_subscribedKDTree == null || await _subscribedKDTree.PerformSelection() == null)
                {
                    processButton.text = "Process";
                    processButton.SetEnabled(true);
                }
            };

            isolateSelectionToggle.RegisterValueChangedCallback(evt =>
            {
                bool value = evt.newValue;
                DataRenderer dataRenderer = RenderManager.Instance.DataRenderer;
                dataRenderer.GetAstrovidioDataSetRenderer().DataMapping.isolateSelection = value;
            });

            dataInfoTextField.value = string.Empty;

            // Shape
            SetSelectionMode(SelectionMode.Sphere);
            sphereButton.clicked += () => SetSelectionMode(SelectionMode.Sphere);
            cubeButton.clicked += () => SetSelectionMode(SelectionMode.Cube);

            // Size
            if (sizeInputFloatField != null)
            {
                sizeInputFloatField.RegisterValueChangedCallback(evt =>
                {
                    selectionSize = evt.newValue;
                    SetSelectionSize(selectionSize);
                });

                sizeInputFloatField.value = defaultSelectionSize;
            }

            // Aggregation
            if (mediaDropdownField != null)
            {
                mediaDropdownField.choices = new System.Collections.Generic.List<string>(
                     Enum.GetNames(typeof(AggregationMode))
                );

                mediaDropdownField.value = aggregationMode.ToString();

                mediaDropdownField.RegisterValueChangedCallback(evt =>
                {
                    if (Enum.TryParse<AggregationMode>(evt.newValue, out var newAggregationMode))
                    {
                        SetAggregationMode(newAggregationMode);
                    }
                });
            }

            // Copy
            if (copyButton != null)
            {
                copyButton.clicked += () =>
                {
                    if (dataInfoTextField != null)
                    {
                        string valueToCopy = $"Aggregation mode: {aggregationMode}\n\n" + dataInfoTextField.value;
                        GUIUtility.systemCopyBuffer = valueToCopy;
                    }
                };
            }

            ShowSelectionGizmo(false);
        }

        private void OnInitializationPerformed()
        {
            SetBodyVisible(true);
        }

        /// <summary>The settings once the KD-tree is built, a placeholder until then.</summary>
        private void SetBodyVisible(bool visible)
        {
            bodyContainer.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            skeletonContainer.style.display = visible ? DisplayStyle.None : DisplayStyle.Flex;
        }

        public void InitInspectorSettings(SelectionMode selectionMode, float selectionSize, string selectionFunction)
        {
            selectionState = false;

            SetSelectionMode(selectionMode);
            SetSelectionSize(selectionSize);
            SetSelectionFunction(selectionFunction);
        }

        public bool GetState()
        {
            return selectionState;
        }

        public void SetInspectorState(bool state)
        {
            selectionState = state;
            sphereButton.parent.SetEnabled(selectionState);
            sizeInputFloatField.parent.SetEnabled(selectionState);
            mediaDropdownField.parent.SetEnabled(selectionState);
            inspectorInfoScrollView.parent.SetEnabled(selectionState);
            SetSelectionMode(selectionMode);
            ShowSelectionGizmo(selectionState);
        }

        private void OnFileRenderStart(Project project, File file)
        {
            Unhook();
            SetBodyVisible(false);
        }

        private void OnFileRenderEnd(Project project, File file)
        {
            Reset();
            TryHookToCurrentKDTree();
        }

        private void TryHookToCurrentKDTree()
        {
            DataRenderer dr = RenderManager.Instance.DataRenderer;
            KDTreeComponent kd = dr?.GetKDTreeComponent();
            Hook(kd);
        }

        private void Hook(KDTreeComponent kd)
        {
            if (kd == null)
            {
                return;
            }

            if (ReferenceEquals(_subscribedKDTree, kd))
            {
                return;
            }

            Unhook();

            _subscribedKDTree = kd;
            _subscribedKDTree.OnSelectionPerformed += OnSelectionPerformed;
            _subscribedKDTree.OnInitializationPerformed += OnInitializationPerformed;
        }

        private void Unhook()
        {
            // ReferenceEquals: the C# events must be released even when Unity already
            // destroyed the old KD-tree.
            if (ReferenceEquals(_subscribedKDTree, null))
            {
                return;
            }
            _subscribedKDTree.OnSelectionPerformed -= OnSelectionPerformed;
            _subscribedKDTree.OnInitializationPerformed -= OnInitializationPerformed;
            _subscribedKDTree = null;
        }

        private void OnSelectionPerformed(float[] obj)
        {

            DataRenderer dataRenderer = RenderManager.Instance.DataRenderer;

            if (dataRenderer == null)
            {
                return;
            }

            string[] headers = dataRenderer.GetDataContainer().DataPack.Columns;
            float[] info = obj;
            // Null when the selection contains no points
            string[] data = info == null ? new[] { "No points selected" } : new string[info.Length];
            for (int i = 0; info != null && i < info.Length; i++)
            {
                data[i] = headers[i] + ": " + info[i];
            }

            processButton.schedule
                .Execute(() =>
                {
                    if (selectionState)
                    {
                        SetInspectorInfo(data);
                    }

                    processButton.text = "Process";
                    processButton.SetEnabled(true);
                })
                .StartingIn(500);
        }

        private void ShowSelectionGizmo(bool visibility)
        {
            DataRenderer dataRenderer = RenderManager.Instance.DataRenderer;
            KDTreeComponent kDTreeComponent = dataRenderer?.GetKDTreeComponent();

            if (kDTreeComponent == null)
            {
                return;
            }

            kDTreeComponent.showSelectionGizmo = visibility;
        }

        private void SetSelectionMode(SelectionMode selectionMode)
        {
            DataRenderer dataRenderer = RenderManager.Instance.DataRenderer;
            KDTreeComponent kDTreeComponent = dataRenderer?.GetKDTreeComponent();

            if (kDTreeComponent == null)
            {
                return;
            }

            switch (selectionMode)
            {
                case SelectionMode.Sphere:
                    sphereButton.AddToClassList("active");
                    cubeButton.RemoveFromClassList("active");
                    this.selectionMode = SelectionMode.Sphere;
                    kDTreeComponent.selectionMode = SelectionMode.Sphere;
                    sizeLabel.text = "Diameter";
                    break;
                case SelectionMode.Cube:
                    cubeButton.AddToClassList("active");
                    sphereButton.RemoveFromClassList("active");
                    this.selectionMode = SelectionMode.Cube;
                    kDTreeComponent.selectionMode = SelectionMode.Cube;
                    sizeLabel.text = "Side";
                    break;
            }

            SetSelectionSize(selectionSize);
        }

        private void SetSelectionSize(float selectionSize)
        {
            DataRenderer dataRenderer = RenderManager.Instance.DataRenderer;
            KDTreeComponent kDTreeComponent = dataRenderer?.GetKDTreeComponent();

            if (kDTreeComponent == null)
            {
                return;
            }

            switch (selectionMode)
            {
                case SelectionMode.Sphere:
                    kDTreeComponent.selectionRadius = selectionSize;
                    break;
                case SelectionMode.Cube:
                    kDTreeComponent.selectionCubeHalfSize = selectionSize;
                    break;
            }
        }

        private void SetAggregationMode(AggregationMode aggregationMode)
        {
            DataRenderer dataRenderer = RenderManager.Instance.DataRenderer;
            KDTreeComponent kDTreeComponent = dataRenderer?.GetKDTreeComponent();

            if (kDTreeComponent == null)
            {
                return;
            }

            this.aggregationMode = aggregationMode;
            kDTreeComponent.aggregationMode = aggregationMode;
        }

        private void SetSelectionFunction(string function)
        {
            throw new NotImplementedException();
        }

        private void SetIsolateSelectionMode(bool state)
        {
            isolateSelectionToggle.value = state;
        }

        private void SetInspectorInfo(string[] data)
        {
            dataInfoTextField.value = string.Empty;

            StringBuilder stringBuilder = new StringBuilder();
            for (int i = 0; i < data.Length; i++)
            {
                if (i > 0)
                {
                    stringBuilder.AppendLine();
                }
                stringBuilder.Append(data[i]);
            }

            dataInfoTextField.value = stringBuilder.ToString();
        }

        public void Reset()
        {
            selectionState = false;
            // The fields show the defaults too, and a later shape change keeps the default size.
            selectionSize = defaultSelectionSize;
            sizeInputFloatField?.SetValueWithoutNotify(defaultSelectionSize);
            mediaDropdownField?.SetValueWithoutNotify(AggregationMode.Average.ToString());
            SetSelectionMode(SelectionMode.Sphere);
            SetSelectionSize(defaultSelectionSize);
            SetAggregationMode(AggregationMode.Average);
            SetIsolateSelectionMode(false);
            ShowSelectionGizmo(false);
            // inspectorToggle.value = false;
        }

    }

}
