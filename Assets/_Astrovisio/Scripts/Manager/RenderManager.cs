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
using CatalogData;
using UnityEngine;

namespace Astrovisio
{
    [Serializable]
    public readonly struct ProjectFile : IEquatable<ProjectFile>
    {

        private readonly int projectId;
        private readonly int fileId;

        public int ProjectId
        {
            get => projectId;
        }

        public int FileId
        {
            get => fileId;
        }

        public ProjectFile(int projectId, int fileId)
        {
            this.projectId = projectId;
            this.fileId = fileId;
        }

        public bool Equals(ProjectFile other)
        {
            return ProjectId == other.ProjectId && FileId == other.FileId;
        }

        public override bool Equals(object obj)
        {
            return obj is ProjectFile other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + ProjectId;
                hash = hash * 31 + FileId;
                return hash;
            }
        }

        public override string ToString()
        {
            return $"P{ProjectId}-F{FileId}";
        }
    }

    /// <summary>
    /// Draws one processed dataset at a time and steps through a project's reel. The datasets
    /// themselves live in the project's <see cref="ProjectSession"/>.
    /// </summary>
    public class RenderManager : MonoBehaviour
    {
        public static RenderManager Instance { get; private set; }

        [Header("Dependencies")]
        [SerializeField] private ProjectManager projectManager;

        [Header("Other")]
        [SerializeField] private DataRenderer dataRendererPrefab;

        // === Events ===
        public event Action<Project, File> OnFileRenderStart;
        public event Action<Project, File> OnFileRenderEnd;

        // === Settings ===
        public DataRenderer DataRenderer { get; set; }

        // === Local ===
        public bool isInspectorModeActive = false;

        /// <summary>The project of the dataset on screen, or null.</summary>
        public Project renderedProject { get; private set; }

        /// <summary>The file of the dataset on screen, or null.</summary>
        public File renderedFile { get; private set; }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("Multiple instances of RenderManager found. Destroying the new one.");
                Destroy(gameObject);
                return;
            }

            Instance = this;
        }

        private void Start()
        {
            SettingsManager.Instance.OnSettingsAdd += OnSettingsAdd;
            projectManager.ProjectClosed += OnProjectClosed;
            projectManager.ProjectDeleted += OnProjectClosed;
        }

        private void OnDestroy()
        {
            SettingsManager.Instance.OnSettingsAdd -= OnSettingsAdd;
            projectManager.ProjectClosed -= OnProjectClosed;
            projectManager.ProjectDeleted -= OnProjectClosed;
        }

        /// <summary>
        /// Tears down the renderer when the project it is showing goes away.
        /// </summary>
        /// <remarks>
        /// The project's session has already dropped its datasets, so the live renderer was the
        /// last thing keeping one of them, and its KD-tree, in memory.
        /// </remarks>
        private void OnProjectClosed(Project project)
        {
            if (project == null || renderedProject == null || renderedProject.Id != project.Id)
            {
                return;
            }

            ClearDataContainer();
            renderedProject = null;
            renderedFile = null;

            // Closing a project frees hundreds of megabytes at once. Collecting here, off
            // any interactive path, is what makes the process footprint actually drop
            // instead of waiting for the next incidental collection.
            Resources.UnloadUnusedAssets();
            GC.Collect();
        }

        private void OnSettingsAdd(ProjectFile projectFile)
        {
            if (renderedProject == null || renderedFile == null)
            {
                return;
            }

            if (renderedProject.Id == projectFile.ProjectId && renderedFile.Id == projectFile.FileId)
            {
                SettingsManager.Instance.SetSettings(renderedProject.Id, renderedFile.Id);
            }
        }

        // === DataContainer ===
        public bool TryGetDataContainer(int projectId, int fileId, out DataContainer dc)
        {
            dc = null;
            return projectManager.TryGetSession(projectId, out ProjectSession session)
                && session.TryGetData(fileId, out dc);
        }

        public bool TryGetDataContainer(Project project, File file, out DataContainer dc)
        {
            if (project == null || file == null)
            {
                dc = null;
                return false;
            }

            return TryGetDataContainer(project.Id, file.Id, out dc);
        }

        // === Reel ===
        public int? GetReelCurrentFileId(int projectId)
        {
            return projectManager.TryGetSession(projectId, out ProjectSession session) ? session.CurrentFileId : null;
        }

        public void RenderReelCurrent(int projectId)
        {
            DataContainer dc = projectManager.TryGetSession(projectId, out ProjectSession session) ? session.CurrentData : null;
            if (dc == null)
            {
                Debug.LogWarning($"[RenderManager] RenderReelCurrent: empty or invalid reel for P{projectId}");
                return;
            }

            RenderDataContainer(dc);
        }

        public void RenderReelNext(int projectId)
        {
            RenderReelStep(projectId, forward: true);
        }

        public void RenderReelPrev(int projectId)
        {
            RenderReelStep(projectId, forward: false);
        }

        private void RenderReelStep(int projectId, bool forward)
        {
            // With one dataset or none there is nothing to step to.
            if (!projectManager.TryGetSession(projectId, out ProjectSession session) || session.ReelCount <= 1)
            {
                return;
            }

            int fileId = forward ? session.MoveNext() : session.MovePrev();
            if (!session.TryGetData(fileId, out DataContainer dc))
            {
                Debug.LogWarning($"[RenderManager] Reel of P{projectId}: no dataset for F{fileId}.");
                return;
            }

            RenderDataContainer(dc);
        }

        // === Render ===
        private void RenderDataContainer(DataContainer dc)
        {
            if (dc == null)
            {
                Debug.LogError("[RenderManager] RenderDataContainer: DataContainer is null.");
                return;
            }

            Project project = dc.Project;
            File file = dc.File;
            OnFileRenderStart?.Invoke(project, file);

            ClearDataContainer();

            DataRenderer = Instantiate(dataRendererPrefab);
            DataRenderer.RenderDataContainer(dc);

            SetNoise(0f);
            SetDataInspector(false, true);
            renderedProject = project;
            renderedFile = file;
            OnFileRenderEnd?.Invoke(project, file);
        }

        public void ClearDataContainer()
        {
            if (DataRenderer != null)
            {
                // Released before Destroy, which only runs at the end of the frame: the
                // next dataset is loaded immediately after this call, so waiting for
                // OnDestroy meant holding both at once.
                DataRenderer.ReleaseData();
                Destroy(DataRenderer.gameObject);
                DataRenderer = null;
            }
        }

        // === Inspector ===
        public void SetDataInspector(bool state, bool debugSphereVisibility)
        {
            // kdTreeComponent = DataRenderer.GetKDTreeComponent();
            // kdTreeComponent.SetDataInspectorVisibility(debugSphereVisibility);
            // isInspectorModeActive = state;

            // if (!XRManager.Instance.IsVRActive)
            // {
            //     Transform cameraTarget = FindAnyObjectByType<CameraTarget>().transform;
            //     DataRenderer.GetKDTreeComponent().controllerTransform = cameraTarget;
            // }
            // else
            // {
            //     // VR Controller...
            // }
        }

        // === Noise ===
        public void SetNoise(float value = 0f)
        {
            if (DataRenderer == null)
            {
                return;
            }

            AstrovisioDataSetRenderer astrovisioDataSetRenderer = DataRenderer.GetAstrovidioDataSetRenderer();
            astrovisioDataSetRenderer.SetNoise(value == 0f ? false : true, value);
        }

        public float GetNoise()
        {
            AstrovisioDataSetRenderer astrovisioDataSetRenderer = DataRenderer.GetAstrovidioDataSetRenderer();
            return astrovisioDataSetRenderer.GetNoiseValue();
        }

        public bool GetNoiseState()
        {
            AstrovisioDataSetRenderer astrovisioDataSetRenderer = DataRenderer.GetAstrovidioDataSetRenderer();
            return astrovisioDataSetRenderer.GetNoiseState();
        }

    }

}
