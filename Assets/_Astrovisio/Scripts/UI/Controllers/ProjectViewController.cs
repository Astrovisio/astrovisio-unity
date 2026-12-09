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
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using System.Collections.Generic;
using System.Threading.Tasks;
using SFB;


namespace Astrovisio
{
    public class ProjectViewController
    {

        // === Dependencies ===
        public ProjectManager ProjectManager { get; }
        public UIManager UIManager { get; }
        public VisualElement Root { get; }
        public Project Project { get; }

        // === UI ===
        private Label projectNameLabel;
        private Label descriptionLabel;
        private Button saveButton;
        private Toggle favouriteToggle;
        private Button editButton;
        private Button deleteButton;
        private Button readMoreButton;
        private Label configFileNameLabel;
        private Toggle checkAllToggle;
        private Button headerNameButton;
        private ScrollView paramScrollView;

        // === Local ===
        private File currentFile;
        private ProjectFilesController projectFilesController;
        private readonly Dictionary<Axis, ParamRowController> selectedAxis = new();
        private readonly List<ParamRowController> paramControllers = new();
        private int scrollViewVersion;

        private enum ScrollViewOrderType { None, AZ, ZA }
        private ScrollViewOrderType scrollViewOrderType = ScrollViewOrderType.None;


        public ProjectViewController(
            ProjectManager projectManager,
            UIManager uiManager,
            VisualElement root,
            Project project)
        {
            ProjectManager = projectManager;
            UIManager = uiManager;
            Root = root;
            Project = project;

            ProjectManager.ProjectUpdated += OnProjectUpdated;
            ProjectManager.FileProcessed += OnFileProcessed;
            ProjectManager.FileUpdated += OnFileUpdated;

            Init();
        }

        private void Init()
        {
            VisualElement topContainer = Root.Q<VisualElement>("TopContainer");
            VisualElement labelContainer = Root.Q<VisualElement>("LabelContainer");

            // Files
            VisualElement filesContainer = topContainer.Q<VisualElement>("FilesContainer");
            projectFilesController = new ProjectFilesController(
                ProjectManager,
                Project,
                filesContainer,
                UIManager.GetUIContext(),
                async () => await UpdateFileOrderCallback(),
                OnFileRowClicked
            );

            // Project Name
            projectNameLabel = topContainer.Q<Label>("ProjectNameLabel");
            projectNameLabel.text = Project.Name;

            // Project Description
            descriptionLabel = topContainer.Q<Label>("DescriptionLabel");
            descriptionLabel.text = Project.Description;

            // Project Buttons
            saveButton = topContainer.Q<Button>("SaveButton");
            favouriteToggle = topContainer.Q<VisualElement>("FavouriteToggle").Q<Toggle>("CheckboxRoot");
            editButton = topContainer.Q<Button>("EditButton");
            deleteButton = topContainer.Q<Button>("DeleteButton");

            // Project Read More
            readMoreButton = topContainer.Q<Button>("ReadMoreButton");
            readMoreButton.clicked += () => UIManager.SetReadMoreViewVisibility(true, Project.Name, Project.Description);

            // Configuration file Label
            configFileNameLabel = labelContainer.Q<Label>("SubtitleLabel");

            // Scroll View
            VisualElement paramsContainer = Root.Q<VisualElement>("ParamsContainer");
            paramScrollView = paramsContainer.Q<ScrollView>("ParamScrollView");

            // Header Checkbox
            checkAllToggle = Root.Q<VisualElement>("AllCheckbox")?.Q<Toggle>("CheckboxRoot");
            if (checkAllToggle != null)
            {
                checkAllToggle.RegisterValueChangedCallback(evt =>
                {
                    bool isChecked = evt.newValue;
                    OnCheckAllToggled(isChecked);
                });
            }

            // Header Name
            headerNameButton = Root.Q<Button>("Name");
            headerNameButton.clicked += () =>
            {
                scrollViewOrderType = scrollViewOrderType switch
                {
                    ScrollViewOrderType.None => ScrollViewOrderType.AZ,
                    ScrollViewOrderType.AZ => ScrollViewOrderType.ZA,
                    _ => ScrollViewOrderType.None
                };
                ApplyScrollViewOrderType();
            };

            currentFile = (Project.Files != null && Project.Files.Count > 0) ? Project.Files.OrderBy(f => f.Order).FirstOrDefault() : null;
            // Debug.Log(currentFile.Id + " - " + currentFile.Name);

            InitFileContainer();
            InitSaveButton();
            InitDeleteButton();
            InitEditButton();
            InitFavouriteToggle();
            _ = InitScrollView();
            InitCheckAllToggle();
            UpdateConfigurationFileLabel();
        }

        public void Dispose()
        {
            projectFilesController.Dispose();
            ProjectManager.ProjectUpdated -= OnProjectUpdated;
            ProjectManager.FileProcessed -= OnFileProcessed;
            ProjectManager.FileUpdated -= OnFileUpdated;
        }

        private async void OnFileRowClicked(FileState fileState)
        {
            if (fileState.file == null || fileState.file == currentFile)
            {
                return;
            }
            // Debug.Log("Is current clicked file processed? " + currentFile.Processed);

            // Saves the edits still waiting before reloading, so the reload cannot undo them.
            // Returns null on any API failure, and this method is async void: an unchecked
            // dereference here surfaces as an unhandled NullReferenceException.
            Project project = await ProjectManager.RefreshProject(Project.Id);
            if (project == null)
            {
                Debug.LogWarning($"[ProjectViewController] Could not reload project {Project.Id}; keeping the current file.");
                return;
            }

            File file = project.GetFile(fileState.file.Id);
            if (file == null)
            {
                Debug.LogWarning($"[ProjectViewController] File {fileState.file.Id} is no longer part of project {Project.Id}.");
                return;
            }

            currentFile = file;
            fileState.file = currentFile;

            // foreach (Variable variable in currentFile.Variables)
            // {
            //     if (variable.Selected == true)
            //     {
            //         Debug.LogError($"{variable.Name} - {variable.XAxis} {variable.YAxis} {variable.ZAxis}");
            //     }
            // }

            _ = InitScrollView();
            InitCheckAllToggle();
            UpdateConfigurationFileLabel();

            // Debug.Log($"[ProjectViewController] Showing file: {currentFile?.Name ?? "none"}");
            ProjectManager.NotifyFileSelected(Project, currentFile);
        }

        private void UpdateConfigurationFileLabel()
        {
            if (currentFile == null)
            {
                return;
            }

            configFileNameLabel.text = currentFile.Name;
        }

        private void OnCheckAllToggled(bool isChecked)
        {
            foreach (ParamRowController paramController in paramControllers)
            {
                paramController.SetSelected(isChecked, true);
            }
            _ = ProjectManager.UpdateFile(Project.Id, currentFile);
        }

        private async Task InitScrollView()
        {
            if (currentFile == null)
            {
                return;
            }


            foreach (ParamRowController paramRowController in paramControllers)
            {
                paramRowController.OnAxisChanged -= HandleOnAxisChanged;
                paramRowController.OnThresholdChanged -= HandleOnThresholdChanged;
                paramRowController.OnStateChanged -= HandleStateChanged;
            }
            paramControllers.Clear();
            paramScrollView.contentContainer.Clear();

            if (Project.Files.Count == 0)
            {
                Debug.LogWarning("No files to display.");
                return;
            }


            // Null when the server has no histograms: the rows are then drawn without them.
            int version = ++scrollViewVersion;
            FileHistogram fileHistogram = await ProjectManager.GetHistogram(Project.Id, currentFile.Id);

            // A newer InitScrollView started while this one was awaiting (fast file clicks):
            // it owns the list now, adding rows here would duplicate them.
            if (version != scrollViewVersion)
            {
                return;
            }

            foreach (Variable variable in currentFile.Variables)
            {
                // Fix to avoid breaking the double slider component
                if (variable.ThrMin == variable.ThrMax)
                {
                    continue;
                }

                TemplateContainer paramRow = UIManager.GetUIContext().paramRowTemplate.CloneTree();
                VisualElement nameContainer = paramRow.Q<VisualElement>("NameContainer");
                nameContainer.Q<Label>("Label").text = variable.Name;


                // Histogram
                List<BinHistogram> binHistogramList = null;
                fileHistogram?.TryGet(variable.Name, out binHistogramList);

                ParamRowController paramRowController = new ParamRowController(ProjectManager, paramRow, currentFile, variable, binHistogramList);
                paramControllers.Add(paramRowController);

                paramRowController.OnAxisChanged += HandleOnAxisChanged;
                paramRowController.OnThresholdChanged += HandleOnThresholdChanged;
                paramRowController.OnStateChanged += HandleStateChanged;

                paramScrollView.Add(paramRowController.Root);
            }

            InitSelectedAxes();
        }

        private void InitSelectedAxes()
        {
            selectedAxis.Clear();
            foreach (ParamRowController paramController in paramControllers)
            {
                if (paramController.Variable.XAxis)
                {
                    // Debug.Log(paramController.Variable.Name + " is X");
                    selectedAxis[Axis.X] = paramController;
                }
                if (paramController.Variable.YAxis)
                {
                    // Debug.Log(paramController.Variable.Name + " is Y");
                    selectedAxis[Axis.Y] = paramController;
                }
                if (paramController.Variable.ZAxis)
                {
                    // Debug.Log(paramController.Variable.Name + " is Z");
                    selectedAxis[Axis.Z] = paramController;
                }
            }
        }

        private void HandleOnAxisChanged(Axis? axis, ParamRowController paramRowController)
        {
            // Debug.LogWarning("HandleOnAxisChanged");
            // Debug.LogWarning(axis == null);

            // File file = ProjectManager.GetFile(Project.Id, paramRowController.File.Id);
            // Variable variableToEdit = file.GetVariable(paramRowController.Variable.Name);

            if (axis == null)
            {
                foreach (var kvp in selectedAxis.ToList())
                {
                    if (kvp.Value == paramRowController)
                    {
                        selectedAxis.Remove(kvp.Key);
                        switch (kvp.Key)
                        {
                            case Axis.X:
                                // Debug.Log("Axis.X 1");
                                paramRowController.Variable.XAxis = false;
                                break;
                            case Axis.Y:
                                // Debug.Log("Axis.Y 1");
                                paramRowController.Variable.YAxis = false;
                                break;
                            case Axis.Z:
                                // Debug.Log("Axis.Z 1");
                                paramRowController.Variable.ZAxis = false;
                                break;
                        }
                    }
                }
                UpdateFile();
                return;
            }

            if (selectedAxis.TryGetValue(axis.Value, out var previous) && previous != paramRowController)
            {
                previous.DeselectAxis(axis.Value);
                // Debug.LogWarning(axis.Value);
                switch (axis.Value)
                {
                    case Axis.X:
                        // Debug.Log("Axis.X 2");
                        previous.Variable.XAxis = false;
                        break;
                    case Axis.Y:
                        // Debug.Log("Axis.Y 2");
                        previous.Variable.YAxis = false;
                        break;
                    case Axis.Z:
                        // Debug.Log("Axis.Z 2");
                        previous.Variable.ZAxis = false;
                        break;
                }
            }

            selectedAxis[axis.Value] = paramRowController;

            switch (axis.Value)
            {
                case Axis.X:
                    // Debug.Log("Axis.X 3");
                    paramRowController.Variable.XAxis = true;
                    paramRowController.Variable.YAxis = false;
                    paramRowController.Variable.ZAxis = false;
                    break;
                case Axis.Y:
                    // Debug.Log("Axis.Y 3");
                    paramRowController.Variable.XAxis = false;
                    paramRowController.Variable.YAxis = true;
                    paramRowController.Variable.ZAxis = false;
                    break;
                case Axis.Z:
                    // Debug.Log("Axis.Z 3");
                    paramRowController.Variable.XAxis = false;
                    paramRowController.Variable.ZAxis = true;
                    paramRowController.Variable.YAxis = false;
                    break;
            }

            UpdateFile();
        }

        private void HandleOnThresholdChanged(Threshold threshold, ParamRowController controller)
        {
            UpdateFile();
        }

        private void HandleStateChanged()
        {
            UpdateFile();
        }

        private void UpdateFile()
        {
            if (currentFile == null)
            {
                return;
            }

            // The burst of changes one interaction produces (assigning an axis clears it on
            // the previous holder, toggling a row clears its three axes) becomes one request.
            ProjectManager.QueueFileSave(Project.Id, currentFile);
        }

        private void InitFileContainer()
        {
            foreach (File file in Project.Files.OrderBy(f => f.Order))
            {
                FileInfo fileInfo = new FileInfo(file.Path, file.Name, file.Size);
                FileState fileState = new FileState(fileInfo, file, file.Processed);
                projectFilesController.AddFile(fileState);
                // Debug.Log($"File /// Name: {file.Name} - Processed: {file.Processed}");
                // Debug.Log($"File added: {fileState.fileInfo.Name} ({fileState.fileInfo.Size} bytes) - {fileState.fileInfo.Path}");
            }
        }

        private void InitSaveButton()
        {
            saveButton.RegisterCallback<ClickEvent>(evt =>
            {
                evt.StopPropagation();
                SaveProjectToJson();
            });
        }

        private void SaveProjectToJson()
        {
            string path = StandaloneFileBrowser.SaveFilePanel("Save Project", "", Project.Name + ".json", "json");
            if (string.IsNullOrEmpty(path))
            {
                // Dialog cancelled.
                return;
            }

            string json = ProjectManager.ExportProjectJson(Project.Id);
            System.IO.File.WriteAllText(path, json, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        private void InitDeleteButton()
        {
            deleteButton.RegisterCallback<ClickEvent>(evt =>
            {
                UIManager.SetDeleteProject(Project);
                evt.StopPropagation();
                // Debug.Log("DeleteButton clicked");
            });
        }

        private void InitEditButton()
        {
            editButton.RegisterCallback<ClickEvent>(evt =>
            {
                UIManager.SetEditProject(Project);
                evt.StopPropagation();
            });
        }

        private void InitFavouriteToggle()
        {
            favouriteToggle.value = Project.Favourite;

            favouriteToggle.RegisterCallback<ClickEvent>(evt =>
            {
                evt.StopPropagation();
            });

            favouriteToggle.RegisterValueChangedCallback(evt =>
            {
                // The cached project changes only if the server accepts the new value.
                _ = ProjectManager.UpdateProject(Project.Id, Project.Name, Project.Description, evt.newValue);
            });
        }

        private void InitCheckAllToggle()
        {
            if (checkAllToggle == null)
            {
                return;
            }

            bool allSelected =
                currentFile?.Variables != null &&
                currentFile.Variables.Count > 0 &&
                currentFile.Variables.All(v => v.Selected);

            checkAllToggle.SetValueWithoutNotify(allSelected);
        }

        private void ApplyScrollViewOrderType()
        {
            if (paramScrollView == null || paramControllers.Count == 0)
            {
                return;
            }

            IEnumerable<ParamRowController> ordered = scrollViewOrderType switch
            {
                ScrollViewOrderType.AZ => paramControllers
                    .OrderBy(pc => pc.Variable?.Name, StringComparer.OrdinalIgnoreCase),
                ScrollViewOrderType.ZA => paramControllers
                    .OrderByDescending(pc => pc.Variable?.Name, StringComparer.OrdinalIgnoreCase),
                _ => paramControllers
            };

            UpdateOrderTypeLabel();

            paramScrollView.contentContainer.Clear();
            foreach (var pc in ordered)
            {
                paramScrollView.Add(pc.Root);
            }
        }

        private void UpdateOrderTypeLabel()
        {
            switch (scrollViewOrderType)
            {
                case ScrollViewOrderType.AZ:
                    headerNameButton.Q<Label>().text = "Name (A-Z)";
                    break;
                case ScrollViewOrderType.ZA:
                    headerNameButton.Q<Label>().text = "Name (Z-A)";
                    break;
                default:
                    headerNameButton.Q<Label>().text = "Name";
                    break;
            }
        }

        private async Task UpdateFileOrderCallback()
        {
            // Debug.Log("UpdateFileOrderCallback");

            List<FileState> uiList = projectFilesController.GetFileList();
            if (Project.Files == null || uiList == null)
            {
                return;
            }

            List<File> original = Project.Files;

            int limit = Math.Min(uiList.Count, original.Count);

            for (int i = 0; i < limit; i++)
            {
                File uiFile = uiList[i].file;
                if (uiFile == null)
                {
                    Debug.LogWarning($"UI slot {i} has null file; skipping.");
                    continue;
                }

                int j = original.FindIndex(f => f.Id == uiFile.Id);
                if (j < 0)
                {
                    Debug.LogWarning($"File with Id={uiFile.Id} not found in Project.Files; skipping.");
                    continue;
                }
                if (j == i)
                {
                    continue;
                }
                (original[i], original[j]) = (original[j], original[i]);
            }

            int[] orderIds = new int[original.Count];
            for (int i = 0; i < original.Count; i++)
            {
                // original[i].Order = i;
                // ProjectManager.UpdateFile(Project.Id, original[i]);

                orderIds[i] = original[i].Id;
            }

            await ProjectManager.UpdateFileOrder(Project.Id, orderIds);

            // Check order
            Debug.LogWarning("CHECK ORDER");
            for (int i = 0; i < Project.Files.Count; i++)
            {
                Debug.Log(Project.Files[i].Order + " - " + Project.Files[i].Name);
            }

            // Debug.Log($"Project.Files reordered to match UI order (first {limit} items). Count={original.Count}");
        }

        private void OnProjectUpdated(Project project)
        {
            if (Project.Id != project.Id)
            {
                return;
            }

            projectNameLabel.text = project.Name;
            descriptionLabel.text = project.Description;
            // Back to the saved value when the server refused the change
            favouriteToggle.SetValueWithoutNotify(project.Favourite);
        }

        private void OnFileProcessed(Project project, File file, DataPack pack)
        {
            if (project == null || project.Id != Project.Id)
            {
                return;
            }

            // Debug.Log($"Project {project.Name}, file {file.Name}, processed {file.Processed}.");
            projectFilesController.SetFileState(file, true);
        }

        private void OnFileUpdated(Project project, File file)
        {
            if (project == null || project.Id != Project.Id)
            {
                return;
            }

            // Debug.Log($"Project {project.Name}, file {file.Name}, updated.");
            projectFilesController.SetFileState(file, false);

            // Debug.LogWarning("CHECK ORDER");
            // for (int i = 0; i < Project.Files.Count; i++)
            // {
            //     Debug.Log(Project.Files[i].Order + " - " + Project.Files[i].Name);
            // }
        }

    }

}
