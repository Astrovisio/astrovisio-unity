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
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

namespace Astrovisio.XR
{
    /// <summary>
    /// The menu on the left controller, in UI Toolkit: opens the panels, takes screenshots,
    /// toggles the axis gizmo and leaves VR. Sits next to the menu's UIDocument; showing
    /// and hiding the menu turns this GameObject on and off.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class XRMenuPanel : MonoBehaviour
    {
        /// <summary>Where the panels open.</summary>
        public enum PanelDisplayMode
        {
            /// <summary>In the scene in front of the user, with a handle to move them.</summary>
            World,
            /// <summary>Docked beside this menu, following the controller; closed with the menu.</summary>
            ControllerMenu
        }

        [Header("Panels")]
        [SerializeField] private PanelDisplayMode panelDisplayMode = PanelDisplayMode.World;
        [Tooltip("Where a panel docks in ControllerMenu mode: its top-left corner. Move it to place the panels.")]
        [SerializeField] private Transform controllerPanelDock;
        [Tooltip("The grabbable shell, with its handle, that holds a panel in World mode. The panel goes on its PanelAnchor child.")]
        [SerializeField] private GameObject panelShell;
        [SerializeField] private XRSettingsPanelUITK settingsPanel;
        [SerializeField] private XRInspectorPanelUITK inspectorPanel;
        [SerializeField] private XRNoisePanelUITK noisePanel;
        [SerializeField] private XRReelPanelUITK reelPanel;

        [Header("Screenshot")]
        [SerializeField] private XRScreenshotUIController xrScreenshotUIController;

        private Label infoLabel;
        private VisualElement noiseIcon;
        private VisualElement axisIcon;
        private VisualElement recorderIcon;

        // UIDocument builds its tree in its own OnEnable, which runs first; the tree is
        // rebuilt on every enable, and the old one goes with the callbacks on it.
        private void OnEnable()
        {
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;

            infoLabel = root.Q<Label>("InfoLabel");
            infoLabel.text = "";
            noiseIcon = root.Q<Button>("NoiseButton").Q<VisualElement>("Icon");
            axisIcon = root.Q<Button>("AxisButton").Q<VisualElement>("Icon");
            recorderIcon = root.Q<Button>("RecorderButton").Q<VisualElement>("Icon");

            root.Q<Button>("ExitVRButton").clicked += HandleExitVRButtonClick;
            AddButton(root, "SettingsButton", "Settings", () => ShowPanel(settingsPanel));
            AddButton(root, "NoiseButton", "Noise", () => ShowPanel(noisePanel));
            AddButton(root, "ScreenshotButton", "Screenshot", () => _ = TakeScreenshot());
            AddButton(root, "RecorderButton", "Screen recorder", HandleRecorderButtonClick);
            AddButton(root, "ReelsButton", "Reels", () => ShowPanel(reelPanel));
            AddButton(root, "AxisButton", "Axis gizmo", HandleAxisButtonClick);
            AddButton(root, "InspectorButton", "Inspector", () => ShowPanel(inspectorPanel));

            UpdateUI();
        }

        private void Update()
        {
            UpdateUI();
        }

        /// <summary>Wires a menu button: its action, and its name under the buttons while hovered.</summary>
        private void AddButton(VisualElement root, string name, string info, Action action)
        {
            Button button = root.Q<Button>(name);
            button.clicked += action;
            button.RegisterCallback<PointerEnterEvent>(_ => infoLabel.text = info);
            button.RegisterCallback<PointerLeaveEvent>(_ => infoLabel.text = "");
        }

        private void UpdateUI()
        {
            RenderManager renderManager = RenderManager.Instance;
            bool noiseActive = renderManager != null && renderManager.DataRenderer != null
                && renderManager.GetNoise() > 0 && renderManager.GetNoiseState();
            noiseIcon.EnableInClassList("active", noiseActive);

            bool axisVisibility = SceneManager.Instance != null && SceneManager.Instance.GetAxisGizmoVisibility();
            axisIcon.EnableInClassList("active", axisVisibility);

            // Also on while recording from the desktop panel, which can stop it too.
            bool recording = RecorderManager.Instance != null && RecorderManager.Instance.IsRecording;
            recorderIcon.EnableInClassList("active", recording);
        }

        // === Handlers ===
        private void HandleExitVRButtonClick()
        {
            XRManager.Instance.ExitVR();
        }

        public async Task TakeScreenshot(bool uiVisibility = false)
        {
            Project currentProject = RenderManager.Instance.renderedProject;
            File currentFile = RenderManager.Instance.renderedFile;
            Settings settings = SettingsManager.Instance.GetCurrentFileSettings();
            settings.Path = currentFile.Path;

            xrScreenshotUIController.SetLabel("TAKING SCREENSHOT...");
            await RunTimerAsync(3f);

            await ScreenshotUtils.TakeScreenshotWithJson(
                currentProject.Name,
                currentFile,
                Camera.main,
                RenderManager.Instance.DataRenderer.GetAstrovidioDataSetRenderer().gameObject,
                settings,
                uiVisibility,
                false);

            xrScreenshotUIController.SetLabel("DONE");
        }

        private void HandleRecorderButtonClick()
        {
            RecorderManager recorderManager = RecorderManager.Instance;
            if (recorderManager == null)
            {
                return;
            }

            if (recorderManager.IsRecording)
            {
                recorderManager.StopRecording();
            }
            else
            {
                // No file dialog in the headset: the default recording folder.
                recorderManager.StartRecording(false);
            }
            UpdateUI();
        }

        private void HandleAxisButtonClick()
        {
            bool axisVisibility = !SceneManager.Instance.GetAxisGizmoVisibility();
            SceneManager.Instance.SetAxesGizmoVisibility(axisVisibility);
            UpdateUI();
        }

        // === Panels ===

        /// <summary>
        /// Opens <paramref name="prefab"/> docked beside the menu or in a shell in front of
        /// the user, after <see cref="panelDisplayMode"/>. One of each kind: an open one is
        /// replaced, wherever it is.
        /// </summary>
        private void ShowPanel<TPanel>(TPanel prefab) where TPanel : XRPanelUITK
        {
            DestroyPanel(FindAnyObjectByType<TPanel>());

            if (prefab == null)
            {
                Debug.LogWarning($"Prefab for {typeof(TPanel).Name} is not assigned.");
                return;
            }

            if (panelDisplayMode == PanelDisplayMode.ControllerMenu && controllerPanelDock != null)
            {
                // One docked window at a time, like a page of the menu.
                CloseDockedPanels();
                Instantiate(prefab, controllerPanelDock, false).Attach(controllerPanelDock, docked: true);
                return;
            }

            GameObject shell = XRManager.Instance != null
                ? XRManager.Instance.InstantiatePanel(panelShell)
                : Instantiate(panelShell);
            if (shell == null)
            {
                return;
            }

            Transform anchor = shell.transform.Find("PanelAnchor");

            TPanel panel = Instantiate(prefab, anchor, false);
            panel.Attach(anchor, docked: false);
            panel.WindowRoot = shell;

            // Centre the panel's surface, not the handle under it, where the shell was put:
            // some panels are tall or wide enough to leave the view.
            shell.transform.position += shell.transform.position - panel.SurfaceCentre;
        }

        public void DestroyAllPanels()
        {
            foreach (XRPanelUITK panel in FindObjectsByType<XRPanelUITK>(FindObjectsSortMode.None))
            {
                DestroyPanel(panel);
            }
        }

        private static void DestroyPanel(XRPanelUITK panel)
        {
            if (panel != null)
            {
                Destroy(panel.WindowRoot);
            }
        }

        /// <summary>Closes the panel docked beside the menu, if any.</summary>
        private void CloseDockedPanels()
        {
            if (controllerPanelDock == null)
            {
                return;
            }

            foreach (Transform docked in controllerPanelDock)
            {
                Destroy(docked.gameObject);
            }
        }

        private async Task RunTimerAsync(float duration)
        {
            xrScreenshotUIController.SetLoaderImage(true, 1f);

            float t = 0f;
            while (t < duration)
            {
                await Task.Yield();

                t += Time.deltaTime;
                float remaining = 1f - Mathf.Clamp01(t / duration);
                xrScreenshotUIController.SetLoaderImage(true, remaining);
            }

            xrScreenshotUIController.SetLoaderImage(false, 0f);
        }

        // === Menu ===
        public void TogglePanel()
        {
            if (gameObject.activeSelf)
            {
                ClosePanel();
            }
            else
            {
                OpenPanel();
            }
        }

        public void OpenPanel()
        {
            gameObject.SetActive(true);
        }

        public void ClosePanel()
        {
            CloseDockedPanels();
            gameObject.SetActive(false);
        }

    }

}
