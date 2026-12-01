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

using System.Collections.Generic;
using UnityEngine.UIElements;
using System.Linq;
using UnityEngine;
using System.Threading.Tasks;
using System;

namespace Astrovisio
{
    public class ProjectSidebarDataController
    {
        // === Dependencies ===
        public ProjectSidebarController ProjectSidebarController { private set; get; }
        public UIManager UIManager { private set; get; }
        public ProjectManager ProjectManager { private set; get; }
        public UIContextSO UIContextSO { private set; get; }
        public Project Project { private set; get; }
        public VisualElement Root { private set; get; }

        // === Other ===
        private VisualElement dataSettingsContainer;
        private Label warningLabel;
        private ScrollView paramsScrollView;
        private DropdownField downsamplingDropdown;
        private Label processedPointsLabel;
        private Button processDataButton;
        private bool isReadyToProcessData;
        private Dictionary<string, VisualElement> paramRowVisualElement = new();
        private File currentFile;
        private EventCallback<ChangeEvent<string>> _downsamplingCallback;


        public ProjectSidebarDataController(
            ProjectSidebarController projectSidebarController,
            UIManager uiManager,
            ProjectManager projectManager,
            UIContextSO uiContextSO,
            Project project,
            VisualElement root)
        {
            ProjectSidebarController = projectSidebarController;
            UIManager = uiManager;
            ProjectManager = projectManager;
            UIContextSO = uiContextSO;
            Project = project;
            Root = root;

            ProjectManager.ProjectOpened += OnProjectOpened;
            ProjectManager.ProjectUpdated += OnProjectUpdated;
            ProjectManager.FileSelected += OnFileSelected;
            ProjectManager.FileUpdated += OnFileUpdated;
            ProjectManager.FileProcessed += OnFileProcessed;


            Init();
        }

        private void Init()
        {
            dataSettingsContainer = Root.Q<VisualElement>("DataSettingsContainer");

            processDataButton = dataSettingsContainer.Q<Button>("ProcessDataButton");
            processDataButton.clicked += OnProcessDataClicked;

            // Same first file as ProjectViewController, so both panels start on the same file.
            currentFile = Project.Files?.OrderBy(f => f.Order).FirstOrDefault();

            InitWarningLabel();
            InitParamsScrollView();
            InitDownsamplingDropdown();
            InitTotalPointsLabel();
            InitProcessedPointsLabel();
        }

        public void Dispose()
        {
            ProjectManager.ProjectOpened -= OnProjectOpened;
            ProjectManager.ProjectUpdated -= OnProjectUpdated;
            ProjectManager.FileSelected -= OnFileSelected;
            ProjectManager.FileUpdated -= OnFileUpdated;
            ProjectManager.FileProcessed -= OnFileProcessed;
        }

        private void InitParamsScrollView()
        {
            paramsScrollView = dataSettingsContainer.Q<ScrollView>("ParamsScrollView");

            UpdateParamsScrollView();
            UpdateChipLabel();
        }

        private void InitDownsamplingDropdown()
        {
            downsamplingDropdown = dataSettingsContainer.Q<DropdownField>("DropdownField");
            if (downsamplingDropdown == null)
            {
                Debug.LogError("DropdownField not found.");
                return;
            }

            if (_downsamplingCallback != null)
            {
                downsamplingDropdown.UnregisterValueChangedCallback(_downsamplingCallback);
            }

            downsamplingDropdown.choices.Clear();
            downsamplingDropdown.choices.AddRange(new[] { "0%", "25%", "50%", "75%" });

            if (currentFile == null)
            {
                Debug.LogWarning("No current file, downsampling dropdown disabled.");
                downsamplingDropdown.SetEnabled(false);
                downsamplingDropdown.SetValueWithoutNotify("0%");
                return;
            }

            downsamplingDropdown.SetEnabled(true);

            string pctText = ((1f - currentFile.Downsampling) * 100f).ToString("0") + "%";
            downsamplingDropdown.SetValueWithoutNotify(pctText);

            if (_downsamplingCallback == null)
            {
                _downsamplingCallback = evt =>
                {
                    string percentageText = evt.newValue.Replace("%", "");
                    if (float.TryParse(
                            percentageText,
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture,
                            out float percentage))
                    {
                        float value = 1f - (percentage / 100f);
                        currentFile.Downsampling = value;

                        Debug.Log($"[Downsampling] Set to {percentage:0}% → value={value:0.##}");
                        _ = ProjectManager.UpdateFile(Project.Id, currentFile);
                        UpdateProcessDataButton();
                    }
                    else
                    {
                        Debug.LogWarning($"Invalid percentage format: '{evt.newValue}'");
                    }
                };
            }

            downsamplingDropdown.RegisterValueChangedCallback(_downsamplingCallback);
        }

        private void InitTotalPointsLabel()
        {
            processedPointsLabel = dataSettingsContainer.Q<VisualElement>("TotalContainer").Q<Label>("PointsNumberLabel");
            processedPointsLabel.text = currentFile != null ? currentFile.TotalPoints.ToString() : "0";
        }

        private void InitProcessedPointsLabel()
        {

            if (currentFile != null && currentFile.Processed)
            {
                processedPointsLabel = dataSettingsContainer.Q<VisualElement>("ProcessedContainer").Q<Label>("PointsNumberLabel");
                processedPointsLabel.text = currentFile.ProcessedPoints.ToString();
            }
            else
            {
                ResetProcessedPointsLabel();
            }

        }


        private void ResetProcessedPointsLabel()
        {
            processedPointsLabel = dataSettingsContainer.Q<VisualElement>("ProcessedContainer").Q<Label>("PointsNumberLabel");
            processedPointsLabel.text = "0";
        }

        private void InitWarningLabel()
        {
            warningLabel = dataSettingsContainer.Q<Label>("Warning");
        }

        private void SetProcessDataButton(bool state)
        {
            processDataButton.SetEnabled(state);

            if (state)
            {
                processDataButton.style.opacity = 1.0f;
            }
            else
            {
                processDataButton.style.opacity = 0.5f;
            }
        }

        private void HandleAxisControl()
        {
            if (currentFile?.Variables == null || currentFile.Variables.Count == 0)
            {
                isReadyToProcessData = false;
                UpdateProcessDataButton();
                warningLabel.style.display = DisplayStyle.None;
                return;
            }

            // 1) Check which axes have been assigned
            bool xAxis = currentFile.Variables.Any(p => p.XAxis);
            bool yAxis = currentFile.Variables.Any(p => p.YAxis);
            bool zAxis = currentFile.Variables.Any(p => p.ZAxis);

            // 2) Count how many distinct axes have been assigned
            int axesCount = (xAxis ? 1 : 0) + (yAxis ? 1 : 0) + (zAxis ? 1 : 0);

            // 3) Processing needs all three axes. Counting flagged variables instead
            // is not equivalent: three variables sharing one axis would pass the check
            // and then produce a dataset with no Y or Z column at all.
            if (axesCount == 3)
            {
                isReadyToProcessData = true;
                UpdateProcessDataButton();
                warningLabel.style.display = DisplayStyle.None;
                return;
            }
            isReadyToProcessData = false;
            UpdateProcessDataButton();

            // 5) Determine the warning message
            switch (axesCount)
            {
                case 0:
                    warningLabel.text = "Select the axes";
                    break;

                case 1:
                    if (xAxis)
                    {
                        warningLabel.text = "Select the Y and Z axes";
                    }
                    else if (yAxis)
                    {
                        warningLabel.text = "Select the X and Z axes";
                    }
                    else if (zAxis)
                    {
                        warningLabel.text = "Select the X and Y axes";
                    }
                    break;

                case 2:
                    if (!xAxis)
                    {
                        warningLabel.text = "Select the X axis";
                    }
                    else if (!yAxis)
                    {
                        warningLabel.text = "Select the Y axis";
                    }
                    else if (!zAxis)
                    {
                        warningLabel.text = "Select the Z axis";
                    }
                    break;

                default:
                    warningLabel.text = string.Empty;
                    break;
            }

            // 6) Show the warning if needed
            warningLabel.style.display =
                string.IsNullOrEmpty(warningLabel.text)
                    ? DisplayStyle.None
                    : DisplayStyle.Flex;
        }

        private void UpdateProcessDataButton()
        {
            if (isReadyToProcessData)
            {
                SetProcessDataButton(true);
                ResetProcessedPointsLabel();
            }
            else
            {
                SetProcessDataButton(false);
            }
        }

        private void OnProcessDataClicked()
        {
            // SetProcessDataButton(false);
            _ = ProcessData();
            // UpdateRenderingParams();
        }

        private async Task ProcessData()
        {
            await ProjectManager.ProcessFile(Project.Id, currentFile.Id);
            InitProcessedPointsLabel();
        }

        private void UpdateChipLabel()
        {
            if (currentFile?.Variables == null || currentFile.Variables.Count == 0)
            {
                ClearChipLabel();
                warningLabel.style.display = DisplayStyle.None;
                return;
            }

            ClearChipLabel();

            foreach (Variable variable in currentFile.Variables)
            {
                if (!paramRowVisualElement.TryGetValue(variable.Name, out VisualElement row))
                {
                    // Debug.LogWarning($"Row not found for param: {paramName}");
                    continue;
                }

                VisualElement labelChip = row.Q<VisualElement>("LabelChip");
                Label labelChipLetter = labelChip.Q<Label>("Letter");

                if (variable.XAxis)
                {
                    labelChip.style.display = DisplayStyle.Flex;
                    labelChipLetter.text = "X";
                }
                else if (variable.YAxis)
                {
                    labelChip.style.display = DisplayStyle.Flex;
                    labelChipLetter.text = "Y";
                }
                else if (variable.ZAxis)
                {
                    labelChip.style.display = DisplayStyle.Flex;
                    labelChipLetter.text = "Z";
                }

                // Debug.Log($"Param: {paramName}, X: {param.XAxis}, Y: {param.YAxis}, Z: {param.ZAxis}");
            }

            HandleAxisControl();
        }

        private void UpdateParamsScrollView()
        {
            paramsScrollView.contentContainer.Clear();
            paramRowVisualElement.Clear();

            // Guard on the CURRENT file
            if (currentFile?.Variables == null || currentFile.Variables.Count == 0)
            {
                Debug.LogWarning("No variables to display.");
                return;
            }

            foreach (Variable variable in currentFile.Variables)
            {
                if (!variable.Selected)
                {
                    continue;
                }
                // Debug.Log("Name: " + variable.Name + " - Selected: " + variable.Selected + " - X: " + variable.XAxis + " - Y: " + variable.YAxis + " - Z: " + variable.ZAxis);

                TemplateContainer row = UIContextSO.sidebarParamRowTemplate.CloneTree();
                row.Q<VisualElement>("LabelContainer").Q<Label>("LabelParam").text = variable.Name;
                VisualElement labelChip = row.Q<VisualElement>("LabelChip");
                labelChip.style.display = DisplayStyle.None;

                // Protect against duplicate keys
                if (!paramRowVisualElement.ContainsKey(variable.Name))
                {
                    paramRowVisualElement.Add(variable.Name, row);
                }

                paramsScrollView.Add(row);
            }
        }

        private void ClearChipLabel()
        {
            foreach (var kvp in paramRowVisualElement)
            {
                // string paramName = kvp.Key;
                VisualElement row = kvp.Value;

                var labelChip = row.Q<VisualElement>("LabelChip");
                labelChip.style.display = DisplayStyle.None;
            }
        }


        // === Events ===
        private void OnProjectOpened(Project project)
        {
            if (Project.Id != project.Id)
            {
                // Debug.Log("RETURNED");
                return;
            }

            UpdateParamsScrollView();
            UpdateChipLabel();
        }

        private void OnProjectUpdated(Project project)
        {
            if (Project.Id != project.Id)
            {
                // Debug.Log("RETURNED");
                return;
            }

            UpdateParamsScrollView();
            UpdateChipLabel();
        }

        private void OnFileSelected(Project project, File file)
        {
            // Debug.Log("I'm: " + Project.Name + " @ " + project.Name + " - " + file.Name);

            if (project == null || file == null || project.Id != Project.Id)
            {
                return;
            }

            if (ReferenceEquals(currentFile, file))
            {
                Debug.LogError("Return?");
                return;
            }

            currentFile = file;

            InitWarningLabel();
            InitParamsScrollView();
            InitDownsamplingDropdown();
            InitTotalPointsLabel();
            InitProcessedPointsLabel();
        }

        private void OnFileUpdated(Project project, File file)
        {
            if (project == null || file == null || project.Id != Project.Id)
            {
                return;
            }

            // Another file of the project was saved: the one on screen did not change.
            if (currentFile == null || currentFile.Id != file.Id)
            {
                return;
            }

            currentFile = ProjectManager.GetLocalFile(Project.Id, file.Id) ?? currentFile;
            UpdateParamsScrollView();
            UpdateChipLabel();
        }

        private void OnFileProcessed(Project project, File file, DataPack pack)
        {
            if (project == null || file == null || project.Id != Project.Id
                || currentFile == null || currentFile.Id != file.Id)
            {
                return;
            }

            InitProcessedPointsLabel();
        }

    }

}
