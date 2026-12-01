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
using System.Linq;
using System.Threading.Tasks;
using CatalogData;
using Newtonsoft.Json;
using UnityEngine;

namespace Astrovisio
{
    public class SettingsManager : MonoBehaviour
    {
        public static SettingsManager Instance { get; private set; }

        [Header("Dependencies")]
        [SerializeField] private APIManager apiManager;
        [SerializeField] private ProjectManager projectManager;

        [Header("Settings")]
        [SerializeField] private bool logRequests;

        // === Events ===
        /// <summary>Raised when a file's render settings were loaded from the server.</summary>
        public event Action<ProjectFile> OnSettingsAdd;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("Multiple instances of SettingsManager found. Destroying the new one.");
                Destroy(gameObject);
                return;
            }

            Instance = this;
        }

        private void Start()
        {
            if (projectManager == null)
            {
                Debug.LogError("[SettingsManager] ProjectManager reference is missing.");
                return;
            }

            // Nothing to do on close or delete: the settings live in the project's session,
            // which goes away with it.
            projectManager.ProjectOpened += OnProjectOpened;
            projectManager.FileProcessed += OnFileProcessed;
            projectManager.FileUpdated += OnFileUpdated;
        }

        private void OnDestroy()
        {
            if (projectManager != null)
            {
                projectManager.ProjectOpened -= OnProjectOpened;
                projectManager.FileProcessed -= OnFileProcessed;
                projectManager.FileUpdated -= OnFileUpdated;
            }
        }

        // === Events ===
        private async void OnFileProcessed(Project project, File file, DataPack pack)
        {
            if (project == null || file == null)
            {
                return;
            }

            try
            {
                await LoadSettings(project.Id, file, defaultsWhenEmpty: true);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SettingsManager] OnFileProcessed -> GetSettings failed for P{project.Id}-F{file.Id}: {ex.Message}");
            }
        }

        private async void OnFileUpdated(Project project, File file)
        {
            if (project == null || file == null)
            {
                return;
            }

            try
            {
                await LoadSettings(project.Id, file, defaultsWhenEmpty: true);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SettingsManager] OnFileUpdated -> GetSettings failed for P{project.Id}-F{file.Id}: {ex.Message}");
            }
        }

        private async void OnProjectOpened(Project project)
        {
            if (project?.Files == null)
            {
                return;
            }

            try
            {
                // Only what is missing: the event also fires when switching back to a project
                // that is already open.
                await Task.WhenAll(project.Files
                    .Where(file => file != null && !TryGetSettings(project.Id, file.Id, out _))
                    .Select(file => LoadSettings(project.Id, file, defaultsWhenEmpty: false))
                    .ToList());
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SettingsManager] Could not load the render settings of P{project.Id}: {ex.Message}");
            }
        }

        /// <summary>
        /// Reads a file's render settings from the server into the project's session. The
        /// cached ones stay available until the answer arrives, so views never find them missing.
        /// </summary>
        /// <param name="defaultsWhenEmpty">
        /// Fill an empty answer with defaults. A file update deletes the render rows and only
        /// processing recreates them, so the defaults stay local until then: the server refuses
        /// settings it has no rows for.
        /// </param>
        private async Task LoadSettings(int projectId, File file, bool defaultsWhenEmpty)
        {
            Settings settings = await apiManager.GetSettings(projectId, file.Id);

            if (defaultsWhenEmpty && (settings.Variables == null || settings.Variables.Count == 0))
            {
                settings.SetDefaults(file);

                if (logRequests)
                {
                    Debug.Log($"[SettingsManager] Settings defaulted for {new ProjectFile(projectId, file.Id)} (var count: {settings.Variables.Count}).");
                }
            }

            FillMissingThresholds(settings, file);
            AddSettings(projectId, file.Id, settings);
        }

        /// <summary>
        /// The server copies a render row's thresholds from the file's selected range, which is
        /// null when the range was never set: such a row has no thresholds at all. Fall back to
        /// the variable's full range so readers can rely on <c>ThrMin</c>/<c>ThrMax</c>.
        /// </summary>
        private static void FillMissingThresholds(Settings settings, File file)
        {
            if (settings?.Variables == null || file?.Variables == null)
            {
                return;
            }

            foreach (Setting setting in settings.Variables)
            {
                Variable variable = file.Variables.Find(v => v.Name == setting.Name);
                if (variable == null)
                {
                    continue;
                }

                setting.ThrMin ??= variable.ThrMin;
                setting.ThrMax ??= variable.ThrMax;
            }
        }

        // === Data ===
        /// <summary>The cached render settings of a file of an open project.</summary>
        public bool TryGetSettings(int projectId, int fileId, out Settings settings)
        {
            settings = null;
            return projectManager.TryGetSession(projectId, out ProjectSession session)
                && session.TryGetSettings(fileId, out settings);
        }

        public Setting GetSetting(int projectId, int fileId, string varName)
        {
            if (string.IsNullOrWhiteSpace(varName))
            {
                return null;
            }

            if (!TryGetSettings(projectId, fileId, out Settings settings) ||
                settings?.Variables == null || settings.Variables.Count == 0)
            {
                Debug.LogWarning($"[SettingsManager] No settings cached for P{projectId}-F{fileId} or no variables present.");
                return null;
            }

            return settings.Variables.Find(s => string.Equals(s.Name, varName, StringComparison.OrdinalIgnoreCase));
        }

        public bool AddSetting(int projectId, int fileId, Setting setting, bool overwrite = true)
        {
            if (setting == null || string.IsNullOrWhiteSpace(setting.Name))
            {
                Debug.LogError("[SettingsManager] AddSetting failed: 'setting' is null or has no Name.");
                return false;
            }

            var key = new ProjectFile(projectId, fileId);

            if (!projectManager.TryGetSession(projectId, out ProjectSession session))
            {
                Debug.LogWarning($"[SettingsManager] AddSetting skipped: project {projectId} is not open.");
                return false;
            }

            // Ensure a Settings container exists for this key
            if (!session.TryGetSettings(fileId, out Settings settings))
            {
                settings = session.SetSettings(fileId, new Settings { Variables = new List<Setting>() });
                Debug.Log($"[SettingsManager] Created new Settings container for {key}.");
            }

            settings.Variables ??= new List<Setting>();

            // Find existing by name (case-insensitive)
            int idx = settings.Variables.FindIndex(s =>
                s != null && string.Equals(s.Name, setting.Name, StringComparison.OrdinalIgnoreCase));

            // If exists and overwrite is false -> skip
            if (idx >= 0 && !overwrite)
            {
                Debug.LogWarning($"[SettingsManager] AddSetting skipped: '{setting.Name}' already exists for {key} and overwrite=false.");
                return false;
            }

            // Determine mapping to enforce uniqueness on
            string selectedMapping = setting.Mapping;
            bool enforceUniqueness =
                !string.IsNullOrWhiteSpace(selectedMapping) &&
                (selectedMapping.Equals("Opacity", StringComparison.OrdinalIgnoreCase) ||
                 selectedMapping.Equals("Colormap", StringComparison.OrdinalIgnoreCase));

            // If we will apply this setting (insert or update), and mapping is Opacity/Colormap,
            // clear the same mapping from all other settings in this file.
            if (enforceUniqueness)
            {
                foreach (var s in settings.Variables)
                {
                    if (s == null) continue;
                    if (string.Equals(s.Name, setting.Name, StringComparison.OrdinalIgnoreCase)) continue;

                    if (string.Equals(s.Mapping, selectedMapping, StringComparison.OrdinalIgnoreCase))
                    {
                        s.Mapping = null; // or "None" if preferisci un valore esplicito
                                          // (opzionale) reset di altri campi legati al mapping
                                          // es: s.InvertMapping = false; s.Colormap = null; ecc. se serve
                    }
                }
            }

            // Apply insert or update. An existing setting keeps its instance: views hold it.
            if (idx >= 0)
            {
                settings.Variables[idx].UpdateFrom(setting);
                Debug.Log($"[SettingsManager] Updated setting '{setting.Name}' for {key} (mapping: {setting.Mapping ?? "None"}).");
            }
            else
            {
                settings.Variables.Add(setting.Clone());
                Debug.Log($"[SettingsManager] Added setting '{setting.Name}' for {key} (mapping: {setting.Mapping ?? "None"}).");
            }

            return true;
        }

        /// <summary>
        /// Stores a file's render settings in its project's session, merged into the instance
        /// views may already hold. Ignored when the project is not open.
        /// </summary>
        public void AddSettings(int projectId, int fileId, Settings settings)
        {
            if (settings == null || !projectManager.TryGetSession(projectId, out ProjectSession session))
            {
                return;
            }

            session.SetSettings(fileId, settings);

            ProjectFile key = new ProjectFile(projectId, fileId);
            if (logRequests)
            {
                Debug.Log($"[SettingsManager] Stored settings for {key} (var count: {settings.Variables?.Count ?? 0}).");
            }
            OnSettingsAdd?.Invoke(key);
        }

        /// <summary>The render settings of the file the current project's reel points at, or null.</summary>
        public Settings GetCurrentFileSettings()
        {
            Project project = projectManager.GetCurrentProject();
            if (project == null || !projectManager.TryGetSession(project.Id, out ProjectSession session))
            {
                return null;
            }

            int? fileId = session.CurrentFileId;
            return fileId.HasValue && session.TryGetSettings(fileId.Value, out Settings settings) ? settings : null;
        }

        // === Render ===
        public void SetAxisSetting(Axis axis, Setting setting)
        {
            if (setting == null)
            {
                Debug.LogError("[SettingsManager] Setting è null.");
                return;
            }

            if (!Enum.TryParse(setting.Scaling, ignoreCase: true, out ScalingType scalingType))
            {
                Debug.LogWarning($"[SettingsManager] Scaling '{setting.Scaling}' not valid. Using default: {ScalingType.Linear}");
                scalingType = ScalingType.Linear;
            }

            float thrMin = (float)(setting.ThrMinSel ?? setting.ThrMin);
            float thrMax = (float)(setting.ThrMaxSel ?? setting.ThrMax);

            RenderManager.Instance.DataRenderer.SetAxisAstrovisio(
                axis,
                setting.Name,
                thrMin,
                thrMax,
                scalingType
            );
        }

        public void SetParamSetting(Setting setting, Settings settings = null)
        {
            switch (setting.Mapping)
            {
                case null:
                    Debug.Log("None: " + setting.Mapping);
                    break;
                case "Opacity":
                    SetOpacity(setting);
                    break;
                case "Colormap":
                    Debug.Log("1 " + setting.Name);
                    SetColormap(setting);
                    break;
                default:
                    break;
            }
        }

        public void SetSettings(int projectId, int fileId)
        {
            if (TryGetSettings(projectId, fileId, out var settings) == false)
            {
                return;
            }

            File file = projectManager.GetLocalFile(projectId, fileId);
            if (file == null)
            {
                return;
            }

            string xAxisName = file.Variables.FirstOrDefault(v => v.XAxis)?.Name;
            string yAxisName = file.Variables.FirstOrDefault(v => v.YAxis)?.Name;
            string zAxisName = file.Variables.FirstOrDefault(v => v.ZAxis)?.Name;

            RemoveOpacity();
            RemoveColormap();
            foreach (Setting setting in settings.Variables)
            {
                // Debug.LogWarning($"{setting.Name} - {setting.Mapping}");

                if (setting.Name == xAxisName)
                {
                    ScalingType scalingType = Enum.TryParse<ScalingType>(setting.Scaling, true, out var parsed) ? parsed : ScalingType.Linear;
                    // Debug.Log(xAxisName);
                    // Debug.Log(setting.ThrMinSel);
                    // Debug.Log(setting.ThrMin);
                    // Debug.Log(setting.ThrMaxSel);
                    // Debug.Log(setting.ThrMax);
                    SetAxis(
                        Axis.X,
                        xAxisName,
                        (float)(setting.ThrMinSel ?? setting.ThrMin),
                        (float)(setting.ThrMaxSel ?? setting.ThrMax),
                        scalingType);
                }
                else if (setting.Name == yAxisName)
                {
                    ScalingType scalingType = Enum.TryParse<ScalingType>(setting.Scaling, true, out var parsed) ? parsed : ScalingType.Linear;
                    SetAxis(
                        Axis.Y,
                        yAxisName,
                        (float)(setting.ThrMinSel ?? setting.ThrMin),
                        (float)(setting.ThrMaxSel ?? setting.ThrMax),
                        scalingType);
                }
                else if (setting.Name == zAxisName)
                {
                    ScalingType scalingType = Enum.TryParse<ScalingType>(setting.Scaling, true, out var parsed) ? parsed : ScalingType.Linear;
                    SetAxis(
                        Axis.Z,
                        zAxisName,
                        (float)(setting.ThrMinSel ?? setting.ThrMin),
                        (float)(setting.ThrMaxSel ?? setting.ThrMax),
                        scalingType);
                }
                else
                {

                }

                switch (setting.Mapping)
                {
                    case null:
                        break;
                    case "Opacity":
                        SetOpacity(setting);
                        break;
                    case "Colormap":
                        SetColormap(setting);
                        break;
                    default:
                        break;
                }
            }

            SetNoise(settings.Noise);
        }

        private void SetOpacity(Setting setting)
        {
            if (setting == null)
            {
                Debug.Log("[SetOpacity] 'setting' is null.");
                return;
            }

            if (RenderManager.Instance.DataRenderer == null)
            {
                Debug.Log("[SetOpacity] DataRenderer is null.");
                return;
            }

            if (!string.Equals(setting.Mapping, "Opacity", StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogError("[SetOpacity] Invalid mapping (expected 'Opacity').");
                return;
            }

            // Parse scaling string into enum with fallback
            if (!Enum.TryParse(setting.Scaling, ignoreCase: true, out ScalingType scaling))
            {
                // Debug.LogWarning($"[SetOpacity] Invalid scaling value '{setting.Scaling}'. Using default: {ScalingType.Linear}");
                scaling = ScalingType.Linear;
            }

            float min = (float)(setting.ThrMinSel ?? setting.ThrMin);
            float max = (float)(setting.ThrMaxSel ?? setting.ThrMax);

            RenderManager.Instance.DataRenderer.SetOpacity(
                setting.Name,
                min,
                max,
                scaling,
                setting.InvertMapping
            );
        }

        private void SetColormap(Setting setting)
        {
            if (setting == null)
            {
                Debug.Log("[SetColormap] Setting is null.");
                return;
            }

            if (RenderManager.Instance.DataRenderer == null)
            {
                Debug.Log("[SetColormap] DataRenderer is null.");
                return;
            }

            if (!string.Equals(setting.Mapping, "Colormap", StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogError("[SetColormap] Invalid mapping (expected 'Opacity').");
                return;
            }

            // Parse colormap string into enum with fallback
            if (!Enum.TryParse(setting.Colormap, ignoreCase: true, out ColorMapEnum colormap))
            {
                Debug.LogWarning($"[SetColormap] Invalid colormap value '{setting.Colormap}'. Using default: {ColorMapEnum.Autumn}");
                colormap = ColorMapEnum.Autumn;
            }

            // Parse scaling string into enum with fallback
            if (!Enum.TryParse(setting.Scaling, ignoreCase: true, out ScalingType scaling))
            {
                // Debug.LogWarning($"[SetColormap] Invalid scaling value '{setting.Scaling}'. Using default: {ScalingType.Linear}");
                scaling = ScalingType.Linear;
            }

            float min = (float)(setting.ThrMinSel ?? setting.ThrMin);
            float max = (float)(setting.ThrMaxSel ?? setting.ThrMax);

            RenderManager.Instance.DataRenderer.SetColormap(
                setting.Name,
                colormap,
                min,
                max,
                scaling,
                setting.InvertMapping
            );
        }

        public void RemoveOpacity()
        {
            if (RenderManager.Instance.DataRenderer)
            {
                RenderManager.Instance.DataRenderer.RemoveOpacity();
            }
        }

        public void RemoveColormap()
        {
            if (RenderManager.Instance.DataRenderer)
            {
                RenderManager.Instance.DataRenderer.RemoveColormap();
            }
        }

        public void SetAxis(Axis axis, string paramName, float thresholdMin, float thresholdMax, ScalingType scalingType)
        {
            // Debug.Log($"{paramName}, {thresholdMin}, {thresholdMax}, {scalingType}");
            RenderManager.Instance.DataRenderer?.SetAxisAstrovisio(axis, paramName, thresholdMin, thresholdMax, scalingType);
        }

        public void SetNoise(float value)
        {
            RenderManager.Instance.SetNoise(value);
        }

        // === API ===
        /// <summary>Reads a file's render settings from the server. Throws when it fails.</summary>
        public Task<Settings> GetSettings(int projectId, int fileId)
        {
            return apiManager.GetSettings(projectId, fileId);
        }

        /// <summary>
        /// Saves a file's render settings: <paramref name="settings"/>, or the cached ones when
        /// null. Throws when the server refuses them.
        /// </summary>
        /// <returns>The settings now held for the file, or null when there was nothing to save.</returns>
        public async Task<Settings> UpdateSettings(int projectId, int fileId, Settings settings = null)
        {
            if (settings == null && !TryGetSettings(projectId, fileId, out settings))
            {
                Debug.LogWarning($"[SettingsManager] No cached settings for {new ProjectFile(projectId, fileId)}: nothing to save.");
                return null;
            }

            UpdateSettingsRequest req = new UpdateSettingsRequest
            {
                Variables = settings.Variables ?? new List<Setting>(),
                Noise = settings.Noise
            };

            if (logRequests)
            {
                Debug.Log(JsonConvert.SerializeObject(req));
            }

            Settings updated = await apiManager.UpdateSettings(projectId, fileId, req);

            // Merged without raising OnSettingsAdd: the callers apply the settings themselves.
            return projectManager.TryGetSession(projectId, out ProjectSession session)
                ? session.SetSettings(fileId, updated)
                : updated;
        }

    }

}
