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
using SFB;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System;
using System.Collections.Generic;

namespace Astrovisio
{

    public class NewProjectViewController
    {
        // === Dependencies ===
        public ProjectManager ProjectManager { get; }
        private UIManager UIManager { get; }

        // === UI ===
        private TextField projectNameField;
        private TextField projectDescriptionField;
        private Button uploadFileButton;
        private Label filesSizeLabel;
        private Button continueButton;
        private Button cancelButton;

        // === Local ===
        private VisualElement root;
        private NewProjectFilesController newProjectfilesController;

        /// <summary>
        /// Floor for <see cref="MaxTotalFileBytes"/>, also used when the platform does
        /// not report how much memory it has.
        /// </summary>
        private const long MinimumTotalFileBytes = 5L * 1024 * 1024 * 1024;

        /// <summary>
        /// Cap on the combined size of the selected files, derived from the machine.
        /// </summary>
        /// <remarks>
        /// Half the installed RAM. Bytes on disk are a loose proxy for what a dataset
        /// actually costs once loaded, so this is a stop against the absurd rather than
        /// a recommended working range: the same file can expand to very different point
        /// counts, and the point count is what the memory cost follows.
        ///
        /// It replaces a hardcoded 5 GB that was identical on a 16 GB laptop and a
        /// 128 GB workstation, which made it both too tight and too loose depending on
        /// where the app ran.
        /// </remarks>
        private static long MaxTotalFileBytes
        {
            get
            {
                // Total physical RAM in MB; 0 on platforms that cannot report it.
                long installedBytes = (long)SystemInfo.systemMemorySize * 1024L * 1024L;
                return Math.Max(installedBytes / 2, MinimumTotalFileBytes);
            }
        }

        public NewProjectViewController(ProjectManager projectManager, UIManager uiManager)
        {
            ProjectManager = projectManager;
            UIManager = uiManager;
        }

        public void Init(VisualElement root)
        {
            this.root = root;
            projectNameField = root.Q<VisualElement>("ProjectNameInputField")?.Q<TextField>();
            projectDescriptionField = root.Q<VisualElement>("ProjectDescriptionInputField")?.Q<TextField>();
            uploadFileButton = root.Q<VisualElement>("AddFileButton").Q<Button>();


            VisualElement filesContainer = this.root.Q<VisualElement>("FilesContainer");
            newProjectfilesController = new NewProjectFilesController(
                filesContainer,
                UIManager.GetUIContext(),
                () => UpdateFilesSizeLabel()
            );

            filesSizeLabel = root.Q<VisualElement>("MemorySizeInfo")?.Q<Label>("SizeLabel");
            continueButton = root.Q<VisualElement>("ContinueButton")?.Q<Button>();
            cancelButton = root.Q<VisualElement>("CancelButton")?.Q<Button>();

            projectNameField.value = string.Empty;
            projectDescriptionField.value = string.Empty;

            if (uploadFileButton != null)
            {
                uploadFileButton.clicked += OnUploadFileClicked;
            }

            if (filesSizeLabel != null)
            {
                filesSizeLabel.text = "0.00KB";
            }

            if (continueButton != null)
            {
                continueButton.clicked += OnContinueClickedHandler;
            }

            if (cancelButton != null)
            {
                cancelButton.clicked += OnCancelClicked;
            }
        }

        public void Dispose()
        {
            if (uploadFileButton != null)
            {
                uploadFileButton.clicked -= OnUploadFileClicked;
            }

            if (continueButton != null)
            {
                continueButton.clicked -= OnContinueClickedHandler;
            }

            if (cancelButton != null)
            {
                cancelButton.clicked -= OnCancelClicked;
            }
        }



        private void OnUploadFileClicked()
        {
            string[] paths = StandaloneFileBrowser.OpenFilePanel("Select file", "", "", true);
            if (paths.Length > 0)
            {
                foreach (string path in paths)
                {
                    if (!System.IO.File.Exists(path))
                    {
                        Debug.LogWarning($"File not found: {path}");
                        continue;
                    }

                    // Check if the file extension is supported (.hdf5 or .fits)
                    string extension = Path.GetExtension(path).ToLowerInvariant();
                    if (extension != ".hdf5" && extension != ".fits")
                    {
                        Debug.LogWarning($"Unsupported file format: {path}");
                        continue;
                    }

                    // Skip if the file is already in the list
                    if (newProjectfilesController.Items.Any(file => file.Path == path))
                    {
                        Debug.Log($"File already added: {path}");
                        continue;
                    }

                    System.IO.FileInfo sysInfo = new System.IO.FileInfo(path);
                    FileInfo fileInfo = new FileInfo(path, sysInfo.Name, sysInfo.Length);
                    newProjectfilesController.AddFile(fileInfo);
                    // Debug.Log($"File added: {fileInfo.name} ({fileInfo.size} bytes) - {fileInfo.path}");
                }
            }

            UpdateFilesSizeLabel();
        }

        private void UpdateFilesSizeLabel()
        {
            long totalBytes = newProjectfilesController.GetTotalSizeBytes();
            long limitBytes = MaxTotalFileBytes;
            bool overLimit = totalBytes > limitBytes;

            filesSizeLabel.text = newProjectfilesController.GetFormattedTotalSize();

            // Without this the only feedback is a greyed-out Continue with no stated
            // reason, and the limit now varies by machine so it cannot be guessed.
            filesSizeLabel.tooltip =
                $"Limit on this machine: {NewProjectFilesController.FormatFileSize(limitBytes)}";

            continueButton.SetEnabled(!overLimit);
            filesSizeLabel.EnableInClassList("over", overLimit);

            if (overLimit)
            {
                Debug.LogWarning(
                    $"[NewProjectViewController] Selected files total "
                    + $"{NewProjectFilesController.FormatFileSize(totalBytes)}, over the "
                    + $"{NewProjectFilesController.FormatFileSize(limitBytes)} limit for this machine.");
            }
        }

        private async void OnContinueClickedHandler()
        {
            await OnContinueClicked();
        }

        private async Task OnContinueClicked()
        {
            // Debug.LogWarning("OnContinueClicked()");
            string name = projectNameField?.value ?? "<empty>";
            string description = projectDescriptionField?.value ?? "<empty>";
            string[] paths = newProjectfilesController.Items
                .Select(file => $"data/{Path.GetFileName(file.Path)}")
                .ToArray();

            try
            {
                Project createdProject = await ProjectManager.CreateProject(name, description, paths, false);
                if (createdProject == null)
                {
                    UIManager.SetLoadingView(false);
                    return;
                }

                // TODO: Back-end should popolate order, not front-end
                List<FileInfo> fileList = newProjectfilesController.GetFileList();

                // Debug.Log("=== createdProject.Files ===");
                // foreach (var f in createdProject.Files)
                //     Debug.Log($"{f.Name} | {f.Path} | {f.Size} | Order={f.Order}");

                // Debug.Log("=== fileList ===");
                // foreach (var f in fileList)
                //     Debug.Log($"{f.Name} | {f.Path} | {f.Size}");

                // int[] fileIdOrder = new int[createdProject.Files.Count];

                if (createdProject.Files != null && createdProject.Files.Count > 0 && fileList.Count == createdProject.Files.Count)
                {
                    for (int i = 0; i < fileList.Count; i++)
                    {
                        // Debug.Log($"{createdProject.Files.Count} @ {createdProject.Files[i].Order} @ {createdProject.Files[i].Name}");
                        File file = createdProject.Files.FirstOrDefault(f => (f.Name + "." + f.Type) == fileList[i].Name); //  && f.Size == fileList[i].Size
                        if (file != null)
                        {
                            file.Order = i;
                            await ProjectManager.UpdateFile(createdProject.Id, file);
                            // Debug.Log("Done: " + file.Order + " - " + file.Name);

                            // fileIdOrder[i] = file.Id;
                        }
                    }
                }

                // createdProject.order
                // _ = ProjectManager.UpdateProject(createdProject.Id, createdProject);

                UIManager.SetLoadingView(false);

                OnExit();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[OnContinueClicked] {ex.Message}");
                throw;
            }
        }


        private void OnCancelClicked()
        {
            OnExit();
        }

        private void OnExit()
        {
            Dispose();
            root.RemoveFromClassList("active");
            root.schedule.Execute(() =>
            {
                projectNameField?.SetValueWithoutNotify(string.Empty);
                projectDescriptionField?.SetValueWithoutNotify(string.Empty);
                // projectManager.FetchAllProjects();
            }).StartingIn(400);
        }

    }

}
