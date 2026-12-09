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
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;

namespace Astrovisio
{
	/// <summary>
	/// Entry point of the data layer: projects, their files and the processed datasets.
	/// Views call it and listen to its events; it never touches the UI.
	/// </summary>
	/// <remarks>
	/// It also assembles the data layer: a <see cref="ProjectStore"/> that keeps the local copy
	/// in step with the server, and a <see cref="ProjectSession"/> for each open project.
	/// </remarks>
	public class ProjectManager : MonoBehaviour
	{
		/// <summary>
		/// How long a file waits for more edits before it is saved: one gesture, like dragging
		/// a threshold, produces a burst of them.
		/// </summary>
		private const int FileSaveDelayMs = 120;
		private const int JobPollIntervalMs = 1000;
		private const string DebugCsvFileName = "project.csv";

		[Header("Dependencies")]
		[SerializeField] private APIManager apiManager;

		[Header("Debug")]
		[SerializeField] private bool saveProjectCSV = false;

		// === Events ===
		public event Action<List<Project>> ProjectsFetched;
		public event Action ProjectsFetchFailed;
		public event Action<Project> ProjectOpened;
		public event Action<Project> ProjectCreated;
		public event Action<Project> ProjectUpdated;
		public event Action<Project> ProjectClosed;
		public event Action<Project> ProjectDeleted;
		public event Action ProjectUnselected;
		public event Action<Project, File> FileSelected;
		public event Action<Project, File> FileUpdated;
		public event Action<Project, File, DataPack> FileProcessed;
		public event Action<string> ApiError;
		/// <summary>Something worked but the user should know about it (e.g. variables left out).</summary>
		public event Action<string> Warning;

		/// <summary>True while an operation the user has to wait for is running.</summary>
		public event Action<bool> BusyChanged;

		/// <summary>Progress of a processing job, from 0 to 1, with a message for the user.</summary>
		public event Action<float, string> ProgressChanged;

		// === Local ===
		private ProjectStore store;
		private readonly Dictionary<int, ProjectSession> sessions = new Dictionary<int, ProjectSession>();
		private readonly Dictionary<int, Task> dataLoads = new Dictionary<int, Task>();
		private Project currentProject;
		private int busyCount;

		/// <summary>
		/// Created on first use rather than in Awake: other components read the project list
		/// from their own OnEnable, which Unity may run before this component's Awake.
		/// </summary>
		private ProjectStore Store
		{
			get
			{
				if (store == null)
				{
					store = new ProjectStore(
						(projectId, file) => apiManager.UpdateFile(projectId, file.Id, UpdateFileRequest.From(file)),
						TimeSpan.FromMilliseconds(FileSaveDelayMs));
					store.FileSaved += OnFileSaved;
					store.QueuedSaveFailed += (projectId, file, error) => ReportError($"Could not save '{file.Name}'", error);
				}
				return store;
			}
		}

		private void Awake()
		{
			if (apiManager == null)
			{
				Debug.LogError("[ProjectManager] APIManager reference is missing.");
				enabled = false;
			}
		}

		private void OnDestroy()
		{
			foreach (ProjectSession session in sessions.Values)
			{
				session.Dispose();
			}
			sessions.Clear();
		}

		// === Queries ===

		public Project GetCurrentProject()
		{
			return currentProject;
		}

		public Project GetLocalProject(int projectId)
		{
			return Store.Get(projectId);
		}

		public File GetLocalFile(int projectId, int fileId)
		{
			return Store.GetFile(projectId, fileId);
		}

		/// <summary>A copy of the list. The projects in it are the live instances.</summary>
		public List<Project> GetProjectList()
		{
			return new List<Project>(Store.Projects);
		}

		/// <summary>The in-memory state of an open project; false when the project is not open.</summary>
		public bool TryGetSession(int projectId, out ProjectSession session)
		{
			return sessions.TryGetValue(projectId, out session);
		}

		// === Projects ===

		public void FetchAllProjects()
		{
			_ = FetchAllProjectsAsync();
		}

		private async Task FetchAllProjectsAsync()
		{
			List<Project> projects = null;

			BeginBusy();
			try
			{
				projects = await apiManager.ReadProjects();
			}
			catch (Exception ex)
			{
				Debug.LogError($"[ProjectManager] Could not load the projects: {ApiException.Describe(ex)}");
			}
			finally
			{
				EndBusy();
			}

			if (projects == null)
			{
				ProjectsFetchFailed?.Invoke();
				return;
			}

			Store.MergeAll(projects);
			ProjectsFetched?.Invoke(GetProjectList());
		}

		/// <summary>Opens a project, loading it from the server the first time.</summary>
		/// <returns>The project, or null when it could not be loaded (the error is reported).</returns>
		public async Task<Project> OpenProject(int projectId)
		{
			if (!sessions.TryGetValue(projectId, out ProjectSession session))
			{
				Project project;
				try
				{
					long readMark = Store.ReadMark;
					project = Store.Merge(await apiManager.ReadProject(projectId), readMark);
				}
				catch (Exception ex)
				{
					ReportError("Could not open the project", ex);
					return null;
				}

				// A second call may have opened it while this one was loading.
				if (!sessions.TryGetValue(projectId, out session))
				{
					session = new ProjectSession(project);
					sessions.Add(projectId, session);
				}
			}

			currentProject = session.Project;
			ProjectOpened?.Invoke(session.Project);
			return session.Project;
		}

		/// <summary>
		/// Reloads a project from the server. Edits still waiting are sent first, so the reload
		/// cannot overwrite them.
		/// </summary>
		/// <returns>The project, or null when it could not be reloaded (the error is reported).</returns>
		public async Task<Project> RefreshProject(int projectId)
		{
			if (!await SaveEditsAsync(projectId))
			{
				// Already reported. Dropping the refused edits lets the reload bring back the
				// server's state; otherwise the file would stay stuck on them.
				Store.DiscardFailedEdits(projectId);
			}

			try
			{
				// Taken before the request: a save confirmed while it is out must survive its answer.
				long readMark = Store.ReadMark;
				Project project = Store.Merge(await apiManager.ReadProject(projectId), readMark);
				SyncSession(projectId);
				return project;
			}
			catch (Exception ex)
			{
				ReportError("Could not reload the project", ex);
				return null;
			}
		}

		/// <summary>Creates a project from data files, ordered as in <paramref name="paths"/>.</summary>
		/// <returns>The project, or null when it could not be created (the error is reported).</returns>
		public async Task<Project> CreateProject(string name, string description, string[] paths)
		{
			BeginBusy();
			try
			{
				Project created;
				Project answer;
				try
				{
					answer = await apiManager.CreateProject(new CreateProjectRequest
					{
						Name = name,
						Description = description,
						Favourite = false,
						Paths = paths
					});
					created = Store.Merge(answer);
				}
				catch (Exception ex)
				{
					ReportError("Could not create the project", ex);
					return null;
				}

				try
				{
					await ApplyFileOrder(created, paths);
				}
				catch (Exception ex)
				{
					ReportError("Could not set the order of the files", ex);
				}

				ProjectCreated?.Invoke(created);
				ReportSkippedVariables(answer);
				return created;
			}
			finally
			{
				EndBusy();
			}
		}

		/// <summary>Gives each file the position of its path in <paramref name="paths"/>.</summary>
		/// <remarks>The server does not order the files of a new project.</remarks>
		private async Task ApplyFileOrder(Project project, string[] paths)
		{
			if (project.Files == null || paths == null)
			{
				return;
			}

			for (int i = 0; i < paths.Length; i++)
			{
				string fileName = Path.GetFileName(paths[i]);
				File file = project.Files.FirstOrDefault(f => Path.GetFileName(f.Path) == fileName);
				if (file == null || file.Order == i)
				{
					continue;
				}

				file.Order = i;
				await Store.SaveAsync(project.Id, file);
			}
		}

		/// <returns>The copy, or null when it could not be made (the error is reported).</returns>
		public async Task<Project> DuplicateProject(string name, string description, Project projectToDuplicate)
		{
			BeginBusy();
			try
			{
				Project duplicated = Store.Merge(await apiManager.DuplicateProject(
					projectToDuplicate.Id,
					new DuplicateProjectRequest { Name = name, Description = description }));

				ProjectCreated?.Invoke(duplicated);
				return duplicated;
			}
			catch (Exception ex)
			{
				ReportError("Could not duplicate the project", ex);
				return null;
			}
			finally
			{
				EndBusy();
			}
		}

		/// <summary>Saves the project's name, description and favourite flag.</summary>
		/// <remarks>
		/// The cached project changes only once the server accepts the values. On a failure
		/// ProjectUpdated is raised with the unchanged project, so views showing the new
		/// values (a toggle already flipped) go back to the saved ones.
		/// </remarks>
		/// <returns>The project, or null when it could not be saved (the error is reported).</returns>
		public async Task<Project> UpdateProject(int projectId, string name, string description, bool favourite)
		{
			UpdateProjectRequest request = new UpdateProjectRequest
			{
				Name = name,
				Favourite = favourite,
				Description = description
			};

			try
			{
				// Metadata only: the files in the answer may predate a file save that
				// finished while this request was out.
				Project updated = Store.MergeMetadata(await apiManager.UpdateProject(projectId, request));
				ProjectUpdated?.Invoke(updated);
				return updated;
			}
			catch (Exception ex)
			{
				ReportError("Could not update the project", ex);
				Project unchanged = Store.Get(projectId);
				if (unchanged != null)
				{
					ProjectUpdated?.Invoke(unchanged);
				}
				return null;
			}
		}

		public void DeleteProject(int projectId)
		{
			_ = DeleteProjectAsync(projectId);
		}

		private async Task DeleteProjectAsync(int projectId)
		{
			Project project = Store.Get(projectId);
			if (project == null)
			{
				Debug.LogWarning($"[ProjectManager] DeleteProject: project {projectId} is not loaded.");
				return;
			}

			try
			{
				await apiManager.DeleteProject(projectId);
			}
			catch (Exception ex)
			{
				ReportError($"Could not delete '{project.Name}'", ex);
				return;
			}

			Store.Remove(projectId);
			DisposeSession(projectId);
			ProjectDeleted?.Invoke(project);
		}

		/// <summary>Closes an open project and frees everything it held in memory.</summary>
		public void CloseProject(int projectId)
		{
			if (!sessions.TryGetValue(projectId, out ProjectSession session))
			{
				return;
			}

			// Edits still waiting go out before the project's views and data are dropped.
			_ = SaveEditsAsync(projectId);

			DisposeSession(projectId);
			ProjectClosed?.Invoke(session.Project);
		}

		public void UnselectProject()
		{
			if (currentProject != null)
			{
				currentProject = null;
				ProjectUnselected?.Invoke();
			}
		}

		// === Files ===

		/// <summary>
		/// Registers the file's edits and saves them shortly: a burst of edits becomes one request.
		/// </summary>
		public void QueueFileSave(int projectId, File file)
		{
			// The processed flag is left alone until the server answers: the save may turn
			// out to be a no-op, or fail, and the dataset would be dropped for nothing.
			if (file != null)
			{
				Store.QueueSave(projectId, file);
			}
		}

		/// <summary>
		/// Registers the file's edits and saves them now. Nothing is sent when nothing changed.
		/// </summary>
		public async Task UpdateFile(int projectId, File file)
		{
			if (file == null)
			{
				return;
			}

			try
			{
				await Store.SaveAsync(projectId, file);
			}
			catch (Exception ex)
			{
				ReportError($"Could not save '{file.Name}'", ex);
			}
		}

		/// <summary>
		/// Like <see cref="UpdateFile"/>, but throws when the server refuses the save, for callers
		/// that must stop on a failure (batch processing) rather than show a toast and go on.
		/// </summary>
		public Task SaveFileOrThrow(int projectId, File file)
		{
			return Store.SaveAsync(projectId, file ?? throw new ArgumentNullException(nameof(file)));
		}

		/// <returns>The new file, or null when it could not be added.</returns>
		public async Task<File> AddFile(int projectId, string path)
		{
			Project project = Store.Get(projectId);
			if (project == null || string.IsNullOrWhiteSpace(path))
			{
				Debug.LogWarning($"[ProjectManager] AddFile: project {projectId} not loaded, or no path.");
				return null;
			}

			File existing = FindFileByPath(project, path);
			if (existing != null)
			{
				return existing;
			}

			string[] paths = (project.Files ?? new List<File>())
				.Select(f => f.Path)
				.Where(p => !string.IsNullOrEmpty(p))
				.Append(path)
				.ToArray();

			Project updated = await ReplaceFiles(projectId, paths, "Could not add the file");
			return FindFileByPath(updated, path);
		}

		/// <returns>False when the file could not be removed.</returns>
		public async Task<bool> RemoveFile(int projectId, int fileId)
		{
			Project project = Store.Get(projectId);
			if (project?.GetFile(fileId) == null)
			{
				Debug.LogWarning($"[ProjectManager] RemoveFile: file {fileId} not found in project {projectId}.");
				return false;
			}

			string[] paths = project.Files
				.Where(f => f.Id != fileId)
				.Select(f => f.Path)
				.Where(p => !string.IsNullOrEmpty(p))
				.ToArray();

			return await ReplaceFiles(projectId, paths, "Could not remove the file") != null;
		}

		/// <summary>Sets the project's files to exactly <paramref name="paths"/> and reloads it.</summary>
		private async Task<Project> ReplaceFiles(int projectId, string[] paths, string errorContext)
		{
			BeginBusy();
			try
			{
				await SaveEditsAsync(projectId);
				Project answer = await apiManager.ReplaceProjectFiles(projectId, new ReplaceProjectFilesRequest { Paths = paths });

				Project updated = Store.Merge(await apiManager.ReadProject(projectId));
				SyncSession(projectId);
				ProjectUpdated?.Invoke(updated);
				ReportSkippedVariables(answer);
				return updated;
			}
			catch (Exception ex)
			{
				ReportError(errorContext, ex);
				return null;
			}
			finally
			{
				EndBusy();
			}
		}

		/// <param name="orderIds">Every file id of the project, in the new order.</param>
		public async Task UpdateFileOrder(int projectId, int[] orderIds)
		{
			Project project = Store.Get(projectId);
			if (project?.Files == null || project.Files.Count == 0)
			{
				Debug.LogWarning($"[UpdateFileOrder] Project {projectId} not found or has no files.");
				return;
			}
			if (orderIds == null || orderIds.Length != project.Files.Count)
			{
				Debug.LogWarning($"[UpdateFileOrder] Invalid order length. Expected {project.Files.Count}, got {orderIds?.Length ?? 0}.");
				return;
			}

			BeginBusy();
			try
			{
				// A file save carries the file's order too, so none may land after the new
				// order and undo it.
				if (!await SaveEditsAsync(projectId))
				{
					return;
				}

				Project updated = Store.Merge(await apiManager.UpdateProject(projectId, new UpdateProjectOrderedRequest
				{
					Name = project.Name,
					Description = project.Description,
					Favourite = project.Favourite,
					Order = orderIds
				}));

				SyncSession(projectId);
				ProjectUpdated?.Invoke(updated);
			}
			catch (Exception ex)
			{
				ReportError("Could not reorder the files", ex);
			}
			finally
			{
				EndBusy();
			}
		}

		public void NotifyFileSelected(Project project, File file)
		{
			if (project == null || file == null)
			{
				Debug.LogWarning("[ProjectManager] NotifyFileSelected: project or file is null.");
				return;
			}

			FileSelected?.Invoke(project, file);
		}

		/// <returns>The histograms, or null when the server has none to give.</returns>
		public async Task<FileHistogram> GetHistogram(int projectId, int fileId)
		{
			try
			{
				return await apiManager.GetHistogram(projectId, fileId);
			}
			catch (Exception ex)
			{
				// Histograms only decorate the threshold sliders: a missing one must not
				// keep the variables from showing.
				Debug.LogWarning($"[ProjectManager] No histogram for P{projectId}-F{fileId}: {ApiException.Describe(ex)}");
				return null;
			}
		}

		// === Processing ===

		/// <summary>
		/// Processes a file on the server and loads the result. Edits still waiting are sent
		/// first, and no edit can be saved while it runs: the server drops the processed result
		/// on every file update.
		/// </summary>
		public async Task ProcessFile(int projectId, int fileId)
		{
			File file = Store.GetFile(projectId, fileId);
			if (file == null)
			{
				Debug.LogWarning($"[ProjectManager] ProcessFile: file {fileId} not found in project {projectId}.");
				return;
			}

			BeginBusy();
			ReportProgress(0f, "sending");
			try
			{
				await Store.RunExclusiveAsync(projectId, file, async () =>
				{
					int jobId = await apiManager.StartProcessing(projectId, fileId);
					await apiManager.WaitForJob(jobId, JobPollIntervalMs, status => ReportProgress(status.Progress, status.Status));

					ReportProgress(1f, "loading");
					DataPack dataPack = await apiManager.GetJobResult(jobId);

					// Checked before anyone is told: a dataset missing an axis column renders
					// as nothing, and the views downstream have no way to report why.
					string axisProblem = FindAxisProblem(file, dataPack);
					if (axisProblem != null)
					{
						throw new ApiException(axisProblem);
					}

					if (saveProjectCSV)
					{
						DebugUtility.SaveDataPackCsv(dataPack, Path.Combine(Application.persistentDataPath, DebugCsvFileName));
					}

					Project fromServer = await apiManager.ReadProject(projectId);
					Store.MergeFile(projectId, fromServer.GetFile(fileId));
					AddProcessedData(projectId, file, dataPack);
				});
			}
			catch (Exception ex)
			{
				ReportError($"Could not process '{file.Name}'", ex);
			}
			finally
			{
				EndBusy();
			}
		}

		/// <summary>
		/// Loads the datasets of the open project's processed files that are not loaded yet.
		/// </summary>
		/// <remarks>
		/// A call made while another is still loading the same project waits for that one, so
		/// a double click does not download every dataset twice.
		/// </remarks>
		public Task LoadProcessedFiles(int projectId)
		{
			if (dataLoads.TryGetValue(projectId, out Task running))
			{
				return running;
			}

			Task load = LoadMissingProcessedFiles(projectId);
			// Already complete when every dataset was loaded: nothing to share.
			if (!load.IsCompleted)
			{
				dataLoads[projectId] = load;
			}
			return load;
		}

		private async Task LoadMissingProcessedFiles(int projectId)
		{
			if (!sessions.TryGetValue(projectId, out ProjectSession session))
			{
				return;
			}

			// Busy is counted: the loader stays up until every caller is done.
			BeginBusy();
			try
			{
				// A copy: the file list can change while a download is awaited.
				foreach (File file in session.Project.Files.ToList())
				{
					if (file.Processed && !session.TryGetData(file.Id, out _))
					{
						await GetProcessedFile(projectId, file.Id);
					}
				}
			}
			finally
			{
				dataLoads.Remove(projectId);
				EndBusy();
			}
		}

		/// <summary>Loads the dataset of a file the server has already processed.</summary>
		public async Task GetProcessedFile(int projectId, int fileId)
		{
			Project project = Store.Get(projectId);
			File file = project?.GetFile(fileId);
			if (file == null)
			{
				Debug.LogWarning($"[GetProcessedFile] File {fileId} not found in project {projectId}.");
				return;
			}

			try
			{
				DataPack dataPack = await apiManager.GetProcessedFile(projectId, fileId);

				if (!file.Processed)
				{
					file.Processed = true;
					ProjectUpdated?.Invoke(project);
				}

				AddProcessedData(projectId, file, dataPack);
			}
			catch (Exception ex)
			{
				ReportError($"Could not load '{file.Name}'", ex);
			}
		}

		/// <summary>
		/// Submits a file for processing without waiting for it or downloading anything.
		/// </summary>
		/// <remarks>
		/// The server creates the file's render settings within this request, so a caller that
		/// only wants to write render settings still has to come through here.
		/// </remarks>
		/// <returns>The job id, or null when it could not be started (the error is reported).</returns>
		public async Task<int?> StartFileProcessing(int projectId, int fileId)
		{
			try
			{
				return await apiManager.StartProcessing(projectId, fileId);
			}
			catch (Exception ex)
			{
				ReportError("Could not start processing", ex);
				return null;
			}
		}

		/// <summary>Waits for a processing job to finish.</summary>
		/// <exception cref="ApiException">The job failed or could not be reached.</exception>
		/// <exception cref="OperationCanceledException">Cancelled.</exception>
		public Task WaitForProcessingJob(int jobId, int pollIntervalMs, Action<JobStatusResponse> onProgress, CancellationToken cancellationToken)
		{
			return apiManager.WaitForJob(jobId, pollIntervalMs, onProgress, cancellationToken);
		}

		private void AddProcessedData(int projectId, File file, DataPack dataPack)
		{
			Project project = Store.Get(projectId);
			file.ProcessedPoints = dataPack.RowCount;

			if (sessions.TryGetValue(projectId, out ProjectSession session))
			{
				// Built here rather than by a listener: the constructor throws on a dataset it
				// cannot use, and a throw inside the event would skip every listener after it.
				session.SetData(file.Id, new DataContainer(dataPack, project, file));
			}

			FileProcessed?.Invoke(project, file, dataPack);
		}

		/// <summary>Why the dataset cannot be drawn with the file's axes, or null when it can.</summary>
		/// <remarks>
		/// The server only exports variables flagged as selected, so an axis assigned to an
		/// unselected variable is missing from the payload. Without this check the renderer
		/// silently draws nothing.
		/// </remarks>
		private static string FindAxisProblem(File file, DataPack dataPack)
		{
			if (file?.Variables == null)
			{
				return null;
			}

			List<string> problems = new List<string>();
			List<string> axisNames = new List<string>();

			foreach ((Axis axis, string label) in new[] { (Axis.X, "X"), (Axis.Y, "Y"), (Axis.Z, "Z") })
			{
				Variable variable = file.GetAxisVariable(axis);
				if (variable == null)
				{
					problems.Add($"no variable assigned to axis {label}");
					continue;
				}

				axisNames.Add(variable.Name);

				if (dataPack.IndexOfColumn(variable.Name) < 0)
				{
					problems.Add($"axis {label} is '{variable.Name}', which is not in the processed data (is it selected?)");
				}
			}

			// Three axes on the same variable collapse every point onto one line, and the
			// columns all exist, so nothing above would catch it.
			if (axisNames.Count == 3 && axisNames.Distinct().Count() < 3)
			{
				problems.Add($"axes must use three different variables, got: {string.Join(", ", axisNames)}");
			}

			return problems.Count == 0 ? null : $"Cannot render '{file.Name}': {string.Join("; ", problems)}.";
		}

		// === Saved projects ===

		/// <summary>
		/// The project, its files and their render settings as JSON, for <see cref="ImportProjectJson"/>.
		/// Render settings are only known for an open project.
		/// </summary>
		/// <returns>The JSON, or null when the project is not loaded.</returns>
		public string ExportProjectJson(int projectId)
		{
			Project project = Store.Get(projectId);
			if (project == null)
			{
				return null;
			}

			List<Settings> filesSettings = new List<Settings>();
			if (sessions.TryGetValue(projectId, out ProjectSession session))
			{
				foreach (File file in project.Files ?? new List<File>())
				{
					if (session.TryGetSettings(file.Id, out Settings settings))
					{
						// A copy: the path belongs in the saved file, not in the live settings.
						filesSettings.Add(new Settings { Path = file.Path, Noise = settings.Noise, Variables = settings.Variables });
					}
				}
			}

			SavedProject saved = new SavedProject { Project = project, FilesSettings = filesSettings };
			return JsonConvert.SerializeObject(saved, Formatting.Indented);
		}

		/// <summary>
		/// Recreates a project saved by <see cref="ExportProjectJson"/>: same files and variable
		/// choices, and the files that were processed processed again with their render settings.
		/// </summary>
		/// <returns>The new project, or null when the import failed (the error is reported).</returns>
		public async Task<Project> ImportProjectJson(string json)
		{
			SavedProject saved;
			try
			{
				saved = JsonConvert.DeserializeObject<SavedProject>(json);
			}
			catch (JsonException ex)
			{
				ReportError("Not a valid project file", ex);
				return null;
			}

			if (saved?.Project?.Files == null || saved.Project.Files.Count == 0)
			{
				ApiError?.Invoke("The project file lists no data files.");
				return null;
			}

			BeginBusy();
			try
			{
				Project project = await CreateProject(saved.Project.Name, saved.Project.Description, saved.GetFilePaths());
				if (project == null)
				{
					return null;
				}

				// Matched by path, not id: ids belong to the server the project was saved from.
				foreach (File savedFile in saved.Project.Files)
				{
					File file = FindFileByPath(project, savedFile.Path);
					if (file == null)
					{
						Debug.LogWarning($"[ProjectManager] Import: '{savedFile.Path}' is not in the new project.");
						continue;
					}

					file.CopyEditsFrom(savedFile);
					await Store.SaveAsync(project.Id, file);
				}

				foreach (File savedFile in saved.Project.Files.Where(f => f.Processed))
				{
					File file = FindFileByPath(project, savedFile.Path);
					if (file == null)
					{
						continue;
					}

					ReportProgress(0f, "sending");
					int jobId = await apiManager.StartProcessing(project.Id, file.Id);
					await apiManager.WaitForJob(jobId, JobPollIntervalMs, status => ReportProgress(status.Progress, status.Status));

					Settings settings = saved.FilesSettings?.Find(s => s != null && s.Path == savedFile.Path);
					if (settings != null)
					{
						await apiManager.UpdateSettings(project.Id, file.Id, new UpdateSettingsRequest
						{
							Variables = settings.Variables ?? new List<Setting>(),
							Noise = settings.Noise
						});
					}
				}

				Project imported = Store.Merge(await apiManager.ReadProject(project.Id));
				ProjectUpdated?.Invoke(imported);
				return imported;
			}
			catch (Exception ex)
			{
				ReportError("Could not import the project", ex);
				return null;
			}
			finally
			{
				EndBusy();
			}
		}

		// === Helpers ===

		private void BeginBusy()
		{
			if (busyCount++ == 0)
			{
				BusyChanged?.Invoke(true);
			}
		}

		private void EndBusy()
		{
			if (--busyCount == 0)
			{
				BusyChanged?.Invoke(false);
			}
		}

		private void ReportProgress(float progress, string status)
		{
			ProgressChanged?.Invoke(progress, ProcessingStatusMessages.GetClientMessage(status));
		}

		/// <summary>
		/// The server leaves out variables without any finite value (all NaN/Inf) and lists them
		/// only in the answer that added the file, so this is the one chance to tell the user.
		/// </summary>
		private void ReportSkippedVariables(Project answer)
		{
			if (answer?.Files == null)
			{
				return;
			}

			string[] lines = answer.Files
				.Where(f => f.SkippedVariables != null && f.SkippedVariables.Count > 0)
				.Select(f => $"{f.Name}: {string.Join(", ", f.SkippedVariables)}")
				.ToArray();

			if (lines.Length == 0)
			{
				return;
			}

			string message = "Variables without finite values were left out. " + string.Join("; ", lines);
			Debug.LogWarning($"[ProjectManager] {message}");
			Warning?.Invoke(message);
		}

		private void ReportError(string context, Exception error)
		{
			if (error is ApiException api)
			{
				Debug.LogError($"[ProjectManager] {context}: {ApiException.Describe(api)}");
				ApiError?.Invoke($"{context}: {api.Message}");
			}
			else
			{
				// Any other exception's message is meant for developers: the user gets the context only.
				Debug.LogError($"[ProjectManager] {context}: {error}");
				ApiError?.Invoke($"{context}.");
			}
		}

		/// <summary>Sends the project's registered edits. A failure is reported, not thrown.</summary>
		/// <returns>False when an edit could not be saved.</returns>
		private async Task<bool> SaveEditsAsync(int projectId)
		{
			try
			{
				await Store.SaveAllAsync(projectId);
				return true;
			}
			catch (Exception ex)
			{
				ReportError("Could not save the latest changes", ex);
				return false;
			}
		}

		private void DisposeSession(int projectId)
		{
			if (sessions.Remove(projectId, out ProjectSession session))
			{
				session.Dispose();
			}

			// Through UnselectProject, so the views get ProjectUnselected and show home again.
			if (currentProject?.Id == projectId)
			{
				UnselectProject();
			}
		}

		private void SyncSession(int projectId)
		{
			if (sessions.TryGetValue(projectId, out ProjectSession session))
			{
				session.SyncReel();
			}
		}

		private void OnFileSaved(int projectId, File file)
		{
			if (sessions.TryGetValue(projectId, out ProjectSession session))
			{
				// The server dropped the processed dataset with the update.
				session.RemoveData(file.Id);
			}

			Project project = Store.Get(projectId);
			if (project?.GetFile(file.Id) == null)
			{
				// Project closed or file removed meanwhile: nobody to tell.
				return;
			}

			// Listeners run while the store holds the file: one that throws must not turn
			// a save the server confirmed into a failure.
			try
			{
				FileUpdated?.Invoke(project, file);
			}
			catch (Exception ex)
			{
				Debug.LogException(ex);
			}
		}

		private static File FindFileByPath(Project project, string path)
		{
			return project?.Files?.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
		}

	}

}
