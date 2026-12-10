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
    /// UI Toolkit version of <see cref="XRSettingsPanel"/>: the render settings of the desktop
    /// project sidebar (axes, parameters and the setting detail) for the dataset on screen.
    /// </summary>
    public class XRSettingsPanelUITK : XRPanelUITK
    {
        [Tooltip("The desktop UI context: the parameter row template comes from it.")]
        [SerializeField] private UIContextSO uiContextSO;

        private ProjectSidebarRenderController renderController;
        private VisualElement settingsPanel;
        private Vector2 listSize;

        protected override void Bind(VisualElement root)
        {
            // The document size of the prefab is the list's; the panel grows for the detail.
            if (listSize == Vector2.zero)
            {
                listSize = Document.worldSpaceSize;
            }
            Document.worldSpaceSize = listSize;
            root.Q<VisualElement>("SidebarFrame").style.height = listSize.y;

            VisualElement sidebar = root.Q<VisualElement>("ProjectSidebarRoot");
            VisualElement render = sidebar.Q<VisualElement>("RenderSettingsContainer");

            // Only the render settings: the data import stays on the desktop and the reel
            // has its own panel. The accordion does not fold here.
            Hide(sidebar.Q<VisualElement>("DataSettingsContainer"));
            Hide(sidebar.Q<VisualElement>("GoToVRButton"));
            Hide(render.Q<VisualElement>("AccordionHeader").Q<VisualElement>("Toggle"));
            Hide(render.Q<VisualElement>("BottonContainer"));
            Hide(render.Q<VisualElement>("AccordionContent").Q<VisualElement>("HeaderContainer"));

            // No scroll wheel in VR: the scroller is the way to scroll.
            render.Q<ScrollView>("ParamSettingsScrollView").verticalScrollerVisibility = ScrollerVisibility.Auto;

            settingsPanel = render.Q<VisualElement>("SettingsPanel");
            settingsPanel.RemoveFromClassList("active");

            Project project = RenderManager.Instance.renderedProject;
            if (project == null)
            {
                return;
            }

            renderController = new ProjectSidebarRenderController(
                null, null, FindAnyObjectByType<ProjectManager>(), uiContextSO, project, sidebar);
            renderController.Refresh();

            RenderManager.Instance.OnFileRenderEnd += OnFileRenderEnd;
        }

        protected override void Unbind()
        {
            if (RenderManager.Instance != null)
            {
                RenderManager.Instance.OnFileRenderEnd -= OnFileRenderEnd;
            }

            renderController?.Dispose();
            renderController = null;
        }

        private void Update()
        {
            // The detail opens, closes and shows the sections of the setting inside the desktop
            // controller, to the right of the list and as tall as they are: the panel grows to
            // take it in, so it can be reached by the ray, and shrinks back after. The top left
            // corner stays where it is (XRPanelUITK.Attach).
            Vector2 size = listSize;
            if (settingsPanel != null && settingsPanel.ClassListContains("active"))
            {
                // Not laid out yet: NaN, which no comparison passes.
                Rect detail = Document.rootVisualElement.WorldToLocal(settingsPanel.worldBound);
                if (detail.xMax > size.x)
                {
                    size.x = detail.xMax;
                }
                if (detail.yMax > size.y)
                {
                    size.y = detail.yMax;
                }
            }

            if (size != Document.worldSpaceSize)
            {
                Document.worldSpaceSize = size;
            }
        }

        private void OnFileRenderEnd(Project project, File file)
        {
            renderController.Refresh();
        }

        private static void Hide(VisualElement element)
        {
            element.style.display = DisplayStyle.None;
        }

    }

}
