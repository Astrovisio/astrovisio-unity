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
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using CatalogData;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Astrovisio
{
    public class XRDataInspectorPanel : MonoBehaviour
    {
        [Header("Shape")]
        [SerializeField] private Button sphereButton;
        [SerializeField] private Image sphereIcon;
        [SerializeField] private TextMeshProUGUI sphereText;
        [SerializeField] private Button cubeButton;
        [SerializeField] private Image cubeIcon;
        [SerializeField] private TextMeshProUGUI cubeText;
        [SerializeField] private Color inactiveButtonColor;
        [SerializeField] private Color activeButtonColor;
        [SerializeField] private Color inactiveIconColor;
        [SerializeField] private Color activeIconColor;

        [Header("Size")]
        [SerializeField] private TextMeshProUGUI sizeLabel;
        [SerializeField] private Slider sizeSlider;
        [SerializeField] private TextMeshProUGUI sizeTMP;

        [Header("Aggregation")]
        [SerializeField] private TMP_Dropdown aggregationDropdown;

        [Header("Other")]
        [SerializeField] private Button processButton;
        [SerializeField] private Toggle isolateToggle;
        [SerializeField] private TextMeshProUGUI dataTMP;
        [SerializeField] private Button closeButton;

        // Local
        private const float DefaultSelectionSize = 0.05f;
        private SelectionMode selectionMode = SelectionMode.Sphere;
        private float selectionSize = DefaultSelectionSize;
        private AggregationMode aggregationMode = AggregationMode.Average;

        /// <summary>
        /// The KD-tree of the dataset on screen. A reel change replaces the renderer, and with
        /// it the KD-tree: the panel moves to the new one and applies its settings again.
        /// </summary>
        private KDTreeComponent kDTreeComponent;
        private bool processing;


        private void Start()
        {
            closeButton.onClick.AddListener(HandleCloseButton);

            // Shape
            sphereButton.onClick.AddListener(() => SetSelectionMode(SelectionMode.Sphere));
            cubeButton.onClick.AddListener(() => SetSelectionMode(SelectionMode.Cube));

            // Size
            sizeSlider.minValue = 0.01f;
            sizeSlider.maxValue = 1f;
            sizeSlider.SetValueWithoutNotify(selectionSize);
            sizeSlider.onValueChanged.AddListener(SetSelectionSize);

            // Aggregation
            aggregationDropdown.ClearOptions();
            aggregationDropdown.AddOptions(new List<string>(Enum.GetNames(typeof(AggregationMode))));
            aggregationDropdown.SetValueWithoutNotify((int)aggregationMode);
            aggregationDropdown.onValueChanged.AddListener(a => SetAggregationMode((AggregationMode)a));

            // Process button
            processButton.onClick.AddListener(OnProcessClicked);

            // Isolate toggle
            isolateToggle.onValueChanged.AddListener(SetIsolateToggle);

            // Data
            dataTMP.text = "";

            RenderManager.Instance.OnFileRenderStart += OnFileRenderStart;
            RenderManager.Instance.OnFileRenderEnd += OnFileRenderEnd;

            UpdateShapeUI();
            UpdateSizeUI();
            Hook(RenderManager.Instance.DataRenderer?.GetKDTreeComponent());
            UpdateProcessButton();
        }

        private void OnDestroy()
        {
            if (RenderManager.Instance != null)
            {
                RenderManager.Instance.OnFileRenderStart -= OnFileRenderStart;
                RenderManager.Instance.OnFileRenderEnd -= OnFileRenderEnd;
            }

            // Closed or replaced: the gizmo belongs to the open panel.
            Unhook(hideGizmo: true);

            closeButton.onClick.RemoveListener(HandleCloseButton);
            processButton.onClick.RemoveListener(OnProcessClicked);
            isolateToggle.onValueChanged.RemoveListener(SetIsolateToggle);
        }

        public void ShowSelectionGizmo(bool value)
        {
            if (kDTreeComponent != null)
            {
                kDTreeComponent.showSelectionGizmo = value;
            }
        }

        private void HandleCloseButton()
        {
            ShowSelectionGizmo(false);
            Destroy(transform.parent.parent.gameObject, 0.1f);
        }

        // === Reel change ===

        private void OnFileRenderStart(Project project, File file)
        {
            // The old renderer is being destroyed: its results no longer apply.
            Unhook(hideGizmo: false);
            dataTMP.text = "";
            UpdateProcessButton();
        }

        private void OnFileRenderEnd(Project project, File file)
        {
            Hook(RenderManager.Instance.DataRenderer?.GetKDTreeComponent());
        }

        private void Hook(KDTreeComponent kd)
        {
            if (kd == null || ReferenceEquals(kDTreeComponent, kd))
            {
                return;
            }

            Unhook(hideGizmo: false);

            kDTreeComponent = kd;
            kDTreeComponent.OnSelectionPerformed += OnSelectionPerformed;
            kDTreeComponent.OnInitializationPerformed += OnKDTreeReady;
            ApplySettings();

            // The trees are built in the background after the reel loads
            if (!kDTreeComponent.IsReady)
            {
                dataTMP.text = "Preparing data...";
            }
            UpdateProcessButton();
        }

        private void OnKDTreeReady()
        {
            dataTMP.text = "";
            UpdateProcessButton();
        }

        private void UpdateProcessButton()
        {
            processButton.interactable = !processing && kDTreeComponent != null && kDTreeComponent.IsReady;
        }

        private void Unhook(bool hideGizmo)
        {
            // ReferenceEquals: the C# event must be released even when Unity already
            // destroyed the old KD-tree.
            if (ReferenceEquals(kDTreeComponent, null))
            {
                return;
            }

            kDTreeComponent.OnSelectionPerformed -= OnSelectionPerformed;
            kDTreeComponent.OnInitializationPerformed -= OnKDTreeReady;
            if (hideGizmo && kDTreeComponent != null)
            {
                kDTreeComponent.showSelectionGizmo = false;
            }
            kDTreeComponent = null;
        }

        /// <summary>
        /// Pushes what the panel shows onto the KD-tree and the dataset renderer, so the
        /// selection always matches the UI. A new KD-tree starts from the prefab defaults.
        /// </summary>
        private void ApplySettings()
        {
            if (kDTreeComponent == null)
            {
                return;
            }

            kDTreeComponent.selectionMode = selectionMode;
            if (selectionMode == SelectionMode.Cube)
            {
                kDTreeComponent.selectionCubeHalfSize = selectionSize;
            }
            else
            {
                kDTreeComponent.selectionRadius = selectionSize;
            }
            kDTreeComponent.aggregationMode = aggregationMode;
            kDTreeComponent.showSelectionGizmo = true;

            AstrovisioDataSetRenderer datasetRenderer = kDTreeComponent.GetComponent<AstrovisioDataSetRenderer>();
            if (datasetRenderer != null && datasetRenderer.DataMapping != null)
            {
                datasetRenderer.DataMapping.isolateSelection = isolateToggle.isOn;
            }
        }

        // === Settings ===

        private void SetSelectionMode(SelectionMode selectionMode)
        {
            this.selectionMode = selectionMode;
            UpdateShapeUI();
            ApplySettings();
        }

        private void SetSelectionSize(float selectionSize)
        {
            this.selectionSize = selectionSize;
            UpdateSizeUI();
            ApplySettings();
        }

        private void SetAggregationMode(AggregationMode aggregationMode)
        {
            this.aggregationMode = aggregationMode;
            ApplySettings();
        }

        private void SetIsolateToggle(bool value)
        {
            ApplySettings();
        }

        private void UpdateShapeUI()
        {
            bool sphere = selectionMode != SelectionMode.Cube;
            SetButtonStyle(sphereButton, sphereIcon, sphereText, sphere);
            SetButtonStyle(cubeButton, cubeIcon, cubeText, !sphere);
            sizeLabel.text = sphere ? "Diameter" : "Side";
        }

        private void UpdateSizeUI()
        {
            sizeTMP.text = selectionSize.ToString("F2", CultureInfo.InvariantCulture);
        }

        private void SetButtonStyle(Button button, Image icon, TextMeshProUGUI label, bool active)
        {
            button.gameObject.GetComponent<Image>().color = active ? activeButtonColor : inactiveButtonColor;
            icon.color = active ? activeIconColor : inactiveIconColor;
            label.color = active ? activeIconColor : inactiveIconColor;
        }

        // === Selection ===

        private async void OnProcessClicked()
        {
            if (kDTreeComponent == null)
            {
                return;
            }

            processing = true;
            UpdateProcessButton();

            try
            {
                // The result reaches the panel through OnSelectionPerformed.
                await kDTreeComponent.PerformSelection();
            }
            finally
            {
                processing = false;
                // The panel can be closed while the selection runs
                if (this != null)
                {
                    UpdateProcessButton();
                }
            }
        }

        private void OnSelectionPerformed(float[] values)
        {
            DataRenderer dataRenderer = RenderManager.Instance.DataRenderer;

            // The container is null once the rendered project is closed and its data released
            if (dataRenderer == null || dataRenderer.GetDataContainer() == null)
            {
                return;
            }

            // Null when the selection contains no points
            if (values == null)
            {
                dataTMP.text = "No points selected";
                return;
            }

            string[] headers = dataRenderer.GetDataContainer().DataPack.Columns;
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < values.Length; i++)
            {
                string name = i < headers.Length ? headers[i] : $"#{i}";
                builder.Append(name).Append(": ").Append(values[i]).Append('\n');
            }
            dataTMP.text = builder.ToString();
        }

    }

}
