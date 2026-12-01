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
using UnityEngine.UIElements;
using UnityEngine;

namespace Astrovisio
{
    public class HomeViewController
    {
        // === Dependencies ===
        public ProjectManager ProjectManager { get; }
        public UIManager UIManager { get; }
        public VisualElement Root { get; }
        public UIContextSO UIContextSO { get; }
        public SideController SideController { get; }

        // === Local ===
        private readonly string[] periodHeaderLabel = new string[3] { "Last week", "Last month", "Older" };
        private readonly Dictionary<int, ProjectRowController> projectControllers = new();

        private VisualElement projectScrollView;
        private bool isSearching = false;
        private string searchValue = "";

        public HomeViewController(
            ProjectManager projectManager,
            UIManager uiManager,
            VisualElement root,
            UIContextSO uiContextSO,
            SideController sideController)
        {
            ProjectManager = projectManager;
            UIManager = uiManager;
            Root = root;
            UIContextSO = uiContextSO;
            SideController = sideController;

            projectScrollView = Root.Q<ScrollView>("ProjectScrollView");
            projectScrollView.Clear();

            ProjectManager.ProjectOpened += OnProjectsOpened;
            ProjectManager.ProjectsFetched += OnProjectsFetched;
            ProjectManager.ProjectCreated += OnProjectCreated;
            ProjectManager.ProjectUpdated += OnProjectUpdated;
            ProjectManager.ProjectDeleted += OnProjectDeleted;
            SideController.GetHomeSidebarController().SearchValueChanged += OnSearchValueChanged;
        }

        private void OnSearchValueChanged(string obj)
        {
            // Debug.Log(obj);
            isSearching = obj.Length > 0;
            searchValue = obj;
            UpdateHomeView();
        }

        private void OnProjectsOpened(Project project)
        {
            UpdateHomeView();
        }

        private void OnProjectsFetched(List<Project> list)
        {
            UpdateHomeView();
        }

        private void OnProjectCreated(Project project)
        {
            UpdateHomeView();
        }

        private void OnProjectUpdated(Project project)
        {
            UpdateHomeView();
        }

        private void OnProjectDeleted(Project project)
        {
            UpdateHomeView();
        }

        private void UpdateHomeView()
        {
            if (isSearching)
            {
                UpdateSearchView();
            }
            else
            {
                UpdateProjectView();
            }
        }

        private void AddProjectRows(VisualElement target, List<Project> projectList, string projectHeader)
        {
            if (!string.IsNullOrEmpty(projectHeader))
            {
                TemplateContainer header = UIContextSO.projectRowHeaderTemplate.CloneTree();
                header.Q<Label>("HeaderLabel").text = projectHeader;
                target.Add(header);
            }

            projectList.Sort((p1, p2) =>
            {
                DateTime p1DateTime = (DateTime)(p1.LastOpened ?? p1.Created);
                DateTime p2DateTime = (DateTime)(p2.LastOpened ?? p2.Created);
                return p2DateTime.CompareTo(p1DateTime);
            });

            foreach (Project project in projectList)
            {
                TemplateContainer projectRow = UIContextSO.projectRowTemplate.CloneTree();

                // Debug.Log("AddProjectRows " + project.Name + " " + project.Id);
                ProjectRowController projectRowController = new ProjectRowController(ProjectManager, UIManager, project, projectRow);
                projectControllers[project.Id] = projectRowController;

                projectRow.RegisterCallback<ClickEvent>(async evt =>
                {
                    Project projectOpened = await ProjectManager.OpenProject(project.Id);
                    if (projectOpened == null)
                    {
                        // Could not be loaded; the error has been reported.
                        return;
                    }

                    UIManager.SetLoadingView(true);

                    foreach (File file in projectOpened.Files)
                    {
                        if (!file.Processed)
                        {
                            continue;
                        }

                        bool alreadyCached = RenderManager.Instance.TryGetDataContainer(projectOpened.Id, file.Id, out _);

                        if (alreadyCached)
                        {
                            // Debug.Log($"[HomeView] Skip GetProcessedFile - cached: {file.Name} (P{projectOpened.Id}, F{file.Id})");
                            continue;
                        }

                        // Debug.Log($"[HomeView] Cache miss, calling GetProcessedFile: {file.Name} (P{projectOpened.Id}, F{file.Id})");
                        await ProjectManager.GetProcessedFile(projectOpened.Id, file.Id);
                    }

                    UIManager.SetLoadingView(false);
                });

                target.Add(projectRow);
            }
        }

        private void UpdateProjectView()
        {
            projectScrollView.Clear();

            DateTime now = DateTime.UtcNow;
            List<Project> projectList = ProjectManager.GetProjectList();
            // Debug.Log(string.Join(", ", projectList.Select(p => p.Name)));
            // projectList = projectManager.GetFakeProjectList();

            // UnityEngine.Debug.Log(projectList.Count);

            List<Project> lastWeekProjectList = projectList
                .Where(p => (p.LastOpened.HasValue && (now - p.LastOpened.Value).TotalDays <= 7) || (p.Created.HasValue && (now - p.Created.Value).TotalDays <= 7))
                .ToList();

            List<Project> lastMonthProjectList = projectList
                .Where(p => p.LastOpened.HasValue)
                .Where(p =>
                {
                    var daysAgo = (now - p.LastOpened.Value).TotalDays;
                    return daysAgo > 7 && daysAgo <= 30;
                })
                .ToList();

            List<Project> olderProjectList = projectList
                .Where(p => p.LastOpened.HasValue && (now - p.LastOpened.Value).TotalDays > 30)
                .ToList();

            if (lastWeekProjectList.Any())
            {
                AddProjectRows(projectScrollView, lastWeekProjectList, periodHeaderLabel[0]);
            }

            if (lastMonthProjectList.Any())
            {
                AddProjectRows(projectScrollView, lastMonthProjectList, periodHeaderLabel[1]);
            }

            if (olderProjectList.Any())
            {
                AddProjectRows(projectScrollView, olderProjectList, periodHeaderLabel[2]);
            }
        }

        private void UpdateSearchView()
        {
            projectScrollView.Clear();

            DateTime now = DateTime.UtcNow;
            List<Project> projectList = ProjectManager.GetProjectList();

            List<Project> filteredProjects = projectList
                .Where(p => p.Name != null && p.Name.IndexOf(searchValue, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            // foreach (var project in filteredProjects)
            // {
            //     Debug.Log(project.Name);
            // }

            AddProjectRows(projectScrollView, filteredProjects, "");
        }

    }
}
