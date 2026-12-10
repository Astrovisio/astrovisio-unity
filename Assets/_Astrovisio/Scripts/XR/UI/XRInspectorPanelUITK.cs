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

using UnityEngine;
using UnityEngine.UIElements;

namespace Astrovisio
{
    /// <summary>
    /// UI Toolkit version of <see cref="XRDataInspectorPanel"/>: the desktop inspector panel
    /// and its controller, in two columns. The inspector is on while the panel is open.
    /// </summary>
    public class XRInspectorPanelUITK : XRPanelUITK
    {
        // The range of the uGUI panel's slider.
        private const float MinSelectionSize = 0.01f;
        private const float MaxSelectionSize = 1f;

        // The settings in the first column, the data info in the second: the panel is wide
        // rather than tall, so it can be reached without raising the arm. The body height is
        // the first column's, slider included.
        private const float ColumnWidth = 288f;
        private const float ColumnGap = 16f;
        private const float BodyHeight = 400f;

        private InspectorSettingController inspectorSettingController;
        private FloatField sizeField;
        private MinMaxSlider sizeSlider;

        protected override void Bind(VisualElement root)
        {
            VisualElement inspectorPanel = root.Q<VisualElement>("InspectorPanel");
            inspectorSettingController = new InspectorSettingController(inspectorPanel);

            // Open means on, and there is no clipboard to copy to in the headset.
            inspectorPanel.Q<VisualElement>("InspectorToggle").style.display = DisplayStyle.None;
            inspectorPanel.Q<Button>("CopyButton").style.display = DisplayStyle.None;

            // The desktop USS selects the elements by their path, so they stay where they are
            // and the body wraps them into columns.
            VisualElement body = inspectorPanel.Q<VisualElement>("BodyContainer");
            body.style.flexDirection = FlexDirection.Column;
            body.style.flexWrap = Wrap.Wrap;
            body.style.alignContent = Align.FlexStart;
            body.style.height = BodyHeight;
            foreach (VisualElement child in body.Children())
            {
                child.style.width = ColumnWidth;
                child.style.flexGrow = 0f;
            }

            VisualElement dataInspector = body.Q<VisualElement>("DataInspectorContainer");
            dataInspector.style.marginLeft = ColumnGap;
            dataInspector.style.height = BodyHeight - ColumnGap;
            dataInspector.style.minHeight = BodyHeight - ColumnGap;
            dataInspector.style.maxHeight = BodyHeight - ColumnGap;

            // The size field cannot be typed into in VR: the desktop slider under it sets it,
            // with one handle like the noise slider.
            sizeField = inspectorPanel.Q<FloatField>("SizeInputFloatField");
            sizeField.formatString = "0.00";
            VisualElement sliderInstance = root.Q<VisualElement>("SizeSlider");
            sizeField.parent.Insert(sizeField.parent.IndexOf(sizeField) + 1, sliderInstance);

            sizeSlider = sliderInstance.Q<MinMaxSlider>();
            sizeSlider[0].pickingMode = PickingMode.Ignore;
            sizeSlider[0][0].pickingMode = PickingMode.Ignore;
            sizeSlider[0][1].pickingMode = PickingMode.Ignore;
            sizeSlider.lowLimit = MinSelectionSize;
            sizeSlider.highLimit = MaxSelectionSize;
            SyncSlider();
            sizeSlider.RegisterValueChangedCallback(OnSizeSliderChanged);

            inspectorSettingController.SetInspectorState(true);

            // After the controller's own handler, which resets it for the new dataset.
            RenderManager.Instance.OnFileRenderEnd += OnFileRenderEnd;
        }

        protected override void Unbind()
        {
            sizeSlider?.UnregisterValueChangedCallback(OnSizeSliderChanged);

            if (RenderManager.Instance != null)
            {
                RenderManager.Instance.OnFileRenderEnd -= OnFileRenderEnd;

                // Closed or replaced: the selection gizmo belongs to the open panel.
                inspectorSettingController?.SetInspectorState(false);
                inspectorSettingController?.Dispose();
            }
            inspectorSettingController = null;
        }

        private void SyncSlider()
        {
            float size = Mathf.Clamp(sizeField.value, MinSelectionSize, MaxSelectionSize);
            sizeSlider.SetValueWithoutNotify(new Vector2(MinSelectionSize, size));
        }

        private void OnSizeSliderChanged(ChangeEvent<Vector2> evt)
        {
            // The field's own callback passes the size to the controller.
            sizeField.value = Mathf.Clamp(sizeSlider.maxValue, MinSelectionSize, MaxSelectionSize);
        }

        private void OnFileRenderEnd(Project project, File file)
        {
            inspectorSettingController.SetInspectorState(true);
            SyncSlider();
        }

    }

}
