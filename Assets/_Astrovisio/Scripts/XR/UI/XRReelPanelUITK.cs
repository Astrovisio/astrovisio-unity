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
    /// UI Toolkit version of <see cref="XRReelPanel"/>: steps through the reel of the
    /// rendered project, keeping the dataset where the user placed it.
    /// </summary>
    public class XRReelPanelUITK : XRPanelUITK
    {
        private ProjectManager projectManager;
        private Button prevButton;
        private Button nextButton;
        private Label reelLabel;

        protected override void Bind(VisualElement root)
        {
            projectManager = FindAnyObjectByType<ProjectManager>();

            prevButton = root.Q<Button>("PrevReelButton");
            nextButton = root.Q<Button>("NextReelButton");
            reelLabel = root.Q<Label>("ReelLabel");

            prevButton.clicked += OnPrevClick;
            nextButton.clicked += OnNextClick;
            RenderManager.Instance.OnFileRenderEnd += OnFileRenderEnd;

            UpdateLabel();
        }

        protected override void Unbind()
        {
            prevButton.clicked -= OnPrevClick;
            nextButton.clicked -= OnNextClick;

            if (RenderManager.Instance != null)
            {
                RenderManager.Instance.OnFileRenderEnd -= OnFileRenderEnd;
            }
        }

        private void OnFileRenderEnd(Project project, File file) => UpdateLabel();

        private void UpdateLabel()
        {
            Project project = GetCurrentProject();
            File file = project != null && projectManager.TryGetSession(project.Id, out ProjectSession session)
                ? session.CurrentFile
                : null;

            reelLabel.text = file?.Name ?? "—";
        }

        private Project GetCurrentProject()
        {
            return projectManager != null ? projectManager.GetCurrentProject() : null;
        }

        private void OnPrevClick() => StepReel(forward: false);

        private void OnNextClick() => StepReel(forward: true);

        private void StepReel(bool forward)
        {
            Project project = GetCurrentProject();
            if (project == null)
            {
                return;
            }

            // Keep where the user placed the dataset. Copy the values: the step replaces the
            // renderer and destroys the old one.
            Transform previous = GetDataTransform();
            bool hasPose = previous != null;
            Vector3 position = hasPose ? previous.position : default;
            Quaternion rotation = hasPose ? previous.rotation : default;
            Vector3 scale = hasPose ? previous.localScale : default;

            if (forward)
            {
                RenderManager.Instance.RenderReelNext(project.Id);
            }
            else
            {
                RenderManager.Instance.RenderReelPrev(project.Id);
            }

            int? currentFileId = RenderManager.Instance.GetReelCurrentFileId(project.Id);
            if (currentFileId.HasValue == false)
            {
                return;
            }

            Transform current = GetDataTransform();
            if (hasPose && current != null)
            {
                current.SetPositionAndRotation(position, rotation);
                current.localScale = scale;
            }

            SettingsManager.Instance.SetSettings(project.Id, currentFileId.Value);
            UpdateLabel();
        }

        private static Transform GetDataTransform()
        {
            DataRenderer dataRenderer = RenderManager.Instance.DataRenderer;
            return dataRenderer != null ? dataRenderer.GetAstrovidioDataSetRenderer().transform : null;
        }

    }

}
