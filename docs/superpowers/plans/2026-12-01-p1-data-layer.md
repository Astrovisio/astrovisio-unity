# P1 – Data layer refactor Implementation Plan

> **Status:** implemented in `6fb4111` (refactor: move project state into ProjectStore and ProjectSession), follow-up fixes in `f2a8794`. Every item below was checked against the code on 2026-12-02. Kept as the rationale for the `ProjectStore` / `ProjectSession` design.

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make the Unity data layer (projects, files, processed datasets, render settings) keep one consistent local copy of the server state, never lose or clobber edits, and free everything a project holds when it is closed or deleted.

**Architecture:** `ProjectManager` stays the entry point (scene component, same events) and becomes the composition root of the data layer. It builds a `ProjectStore` (identity map + unit of work: one live instance per project/file, explicit edit registration, one save per file at a time, debounce) and one `ProjectSession` per open project (processed datasets, reel + cursor, render settings). `APIManager` becomes a plain `Task<T>` client that throws `ApiException`. The UI is driven through events (`BusyChanged`, `ProgressChanged`, `ProjectsFetchFailed`) instead of being called from the data layer. Strangler approach: public methods used by views keep their names where possible; views are not rewritten (that is P3).

**Tech Stack:** Unity 6000.0.43f1, C# 9 (`LangVersion 9.0`, `netstandard2.1`), Newtonsoft.Json, UnityWebRequest, NUnit (Unity Test Framework, EditMode).

## Global Constraints

- C# 9 only: no records/`init`, no file-scoped namespaces, no raw strings.
- Keep every MonoBehaviour attached to `MainScene` (APIManager, ProjectManager, SettingsManager, ReelManager, RenderManager, BotManager, UIManager): same class and file name, no new `[SerializeField]` that needs wiring, no scene/prefab edits.
- Main thread only (Unity synchronization context). No `ConfigureAwait(false)`.
- `PUT …/file` on the server deletes the processed result and the render settings: a file is sent only after an explicit edit registration (`QueueFileSave` / `UpdateFile`), never because a field differs by accident.
- No commits unless the user asks.
- Compile check (baseline 0 errors, 4 warnings):
  - `dotnet build Assembly-CSharp.csproj -nologo -v:q`
  - `dotnet build Assembly-CSharp-Editor.csproj -nologo -v:q`

## File map

| File | Change | Responsibility after P1 |
|---|---|---|
| `Assets/_Astrovisio/Scripts/API/ApiException.cs` | new | Failed request, message meant for the user |
| `Assets/_Astrovisio/Scripts/Manager/APIManager.cs` | rewrite | HTTP client, `Task<T>` + `ApiException`, shared job polling `WaitForJob` |
| `Assets/_Astrovisio/Scripts/Manager/ProjectStore.cs` | new | Identity map + unit of work for file edits |
| `Assets/_Astrovisio/Scripts/Manager/ProjectSession.cs` | new | Per open project: datasets, reel + cursor, render settings |
| `Assets/_Astrovisio/Scripts/Manager/ProjectManager.cs` | rewrite | Entry point + composition root, no UI dependency |
| `Assets/_Astrovisio/Scripts/Manager/SettingsManager.cs` | data part rewritten | Settings cache now in the session; apply-to-renderer part untouched (P2) |
| `Assets/_Astrovisio/Scripts/Manager/RenderManager.cs` | edit | Reads reel/data from the session; dead facade methods removed |
| `Assets/_Astrovisio/Scripts/Manager/ReelManager.cs` | emptied | Kept only so the scene component does not go missing |
| `Assets/_Astrovisio/Scripts/Data/{Project,File,Variable,Settings,ProjectReel}.cs` | edit | Merge helpers, edit fingerprint, `TotalPoints` merge |
| `Assets/_Astrovisio/Scripts/API/Requests/UpdateFileRequest.cs` | edit | `From(File)` factory |
| `Assets/_Astrovisio/Scripts/Utils/DebugUtility.cs` | edit | `SaveDataPackCsv` (moved from ProjectManager) |
| `Assets/Editor/Astrovisio/ProjectStoreTests.cs` | new | EditMode tests of the store |
| Callers: `UIManager`, `BotManager`, `XRReelPanel`, `ProjectViewController`, `ParamRowController`, `ContentController`, `DeleteProjectViewController`, `HomeViewController`, `NewProjectViewController` | edit | Adapt to the new API (smallest change each) |
| `Scripts/API/DebugAPIManager.cs`, `Editor/Astrovisio/DebugAPIManagerEditor.cs` | delete | Dead code (in no scene/prefab) |

## Tasks

### Task 1: Model support
- [x] `File.GetEditFingerprint()` (internal): downsampling, order, per variable name/selected/axes/effective thresholds (`ThrMinSel ?? ThrMin`, so the views' null→min normalisation is not an edit). Processed state excluded.
- [x] `File.CopyEditsFrom(File)` (internal) for import; `File.UpdateFrom` also copies `TotalPoints`.
- [x] `Variable.AppendEditFingerprint(StringBuilder)`.
- [x] `Project.UpdateFrom(Project, Func<File,bool> keepLocalFile = null)`, `Project.UpdateMetadataFrom(Project)`, null-safe `GetFile`.
- [x] `Settings.UpdateFrom(Settings)` (identity-preserving, by variable name).
- [x] `ProjectReel.Count`, `UpdateFileRequest.From(File)`.

### Task 2: ProjectStore (TDD)
**Interfaces (produces):**
```csharp
public sealed class ProjectStore
{
    public ProjectStore(Func<int, File, Task<File>> sendFile, TimeSpan saveDelay, Func<TimeSpan, CancellationToken, Task> delay = null);
    public event Action<int, File> FileSaved;
    public event Action<int, File, Exception> QueuedSaveFailed;
    public IReadOnlyList<Project> Projects { get; }
    public Project Get(int projectId);
    public File GetFile(int projectId, int fileId);
    public Project Merge(Project fromServer);
    public void MergeAll(IEnumerable<Project> fromServer);
    public Project MergeMetadata(Project fromServer);
    public File MergeFile(int projectId, File fromServer);
    public void Remove(int projectId);
    public bool HasUnsavedChanges(int projectId, File file);
    public bool QueueSave(int projectId, File file);
    public Task<bool> SaveAsync(int projectId, File file);
    public Task SaveAllAsync(int projectId);
    public Task RunExclusiveAsync(int projectId, File file, Func<Task> operation);
}
```
- [x] Write `Assets/Editor/Astrovisio/ProjectStoreTests.cs` (NUnit, synchronous, single-thread loop + manual clock + fake server): merge keeps instance; merge skips registered edits; no-op queue sends nothing; burst → one request with latest state; never two requests per file; old answer does not overwrite newer edits; exclusive operation runs after queued edits and holds later saves; unregistered changes are not sent; failed save stays unsaved and is retried.
- [x] Run via scratch console runner (compiles the test + store + models, invokes `[Test]` methods): expect build failure (no `ProjectStore`).
- [x] Implement `ProjectStore.cs`.
- [x] Run runner: all PASS. Build `Assembly-CSharp` + `Assembly-CSharp-Editor`: 0 errors.

### Task 3: APIManager + ApiException
**Produces:** `ReadProjects`, `ReadProject`, `CreateProject`, `UpdateProject`, `DuplicateProject`, `DeleteProject`, `ReplaceProjectFiles`, `UpdateFile`, `GetHistogram`, `GetProcessedFile`, `GetSettings`, `UpdateSettings`, `StartProcessing` → `Task<int>`, `GetJobStatus`, `WaitForJob(int jobId, int pollIntervalMs, Action<JobStatusResponse> onProgress, CancellationToken)`, `GetJobResult`. All throw `ApiException`; a null answer is an error; error text never read from a `DownloadHandlerFile`.
- [x] Rewrite; remove singleton/`DontDestroyOnLoad`.

### Task 4: ProjectSession
**Produces:** `Project`, `TryGetData`, `SetData`, `RemoveData`, `SyncReel`, `ReelCount`, `CurrentFileId`, `CurrentData`, `CurrentFile`, `MoveNext`, `MovePrev`, `TryGetSettings`, `SetSettings` (merges), `Dispose`.

### Task 5: ProjectManager
**Produces (new/changed):** events `BusyChanged(bool)`, `ProgressChanged(float,string)`, `ProjectsFetchFailed`; `TryGetSession`, `RefreshProject` (replaces `GetProject`, saves first, no side effects), `QueueFileSave`, `UpdateFile` (no-op when nothing changed), `CreateProject(name, description, paths)` (orders files by `paths`), `DeleteProject(int)`, `ExportProjectJson(int)`, `ImportProjectJson(string)` (files matched by path), `GetHistogram`, `WaitForProcessingJob`. `ProjectUpdated` always carries the cached instance. Close and delete dispose the session.

### Task 6: SettingsManager (data part)
- [x] Cache in session (`AddSettings` merges), load per file on open only when missing, no removal window on refresh, `UpdateSettings` merges the answer, `GetCurrentFileSettings` null-safe; remove `GetCurrentProjectFilesSettings`, `RemoveSetting(s)`, `OnProjectClosed`.

### Task 7: RenderManager, ReelManager
- [x] RenderManager reads the session; remove `TryGetReel`, `GetReelOrderedIds`, `SetReelOrder`, `RemoveFromReel`, `ClearReel`, `RemoveReel`, `RenderFile`×2, unused fields; `renderedProject/renderedFile` read-only outside.
- [x] ReelManager emptied (scene keeps the component).

### Task 8: Callers
- [x] UIManager subscribes to busy/progress/fetch-failed; screenshot reads reel via RenderManager.
- [x] BotManager: shared polling (`WaitForProcessingJob` + `CancellationTokenSource`), reel via session.
- [x] XRReelPanel: reel via session.
- [x] ProjectViewController: `QueueFileSave` instead of its debouncer, `RefreshProject`, `GetHistogram` null-safe, save-to-JSON dialog (cancel handled).
- [x] ParamRowController: notify threshold changes immediately (debounce lives in the store).
- [x] ContentController: load-from-JSON dialog → `ImportProjectJson`.
- [x] DeleteProjectViewController: only `DeleteProject(id)`.
- [x] HomeViewController: stop when `OpenProject` returns null.
- [x] NewProjectViewController: `CreateProject(name, description, paths)`, ordering loop removed.
- [x] DebugUtility `SaveDataPackCsv`; delete DebugAPIManager (+ editor, + metas).

### Task 9: Verification
- [x] Both builds: 0 errors, no new warnings.
- [x] Store tests: all PASS (console runner); same file runs in Unity Test Runner (EditMode).
- [x] Grep: no `ReelManager.Instance`, `APIManager.Instance`, `uiManager.` in ProjectManager, no callback-style API calls.
- [x] Independent review of the diff (subagent).
- [x] Manual smoke test in Unity (list in the final message).

## Bug → task

| Bug | Fixed by |
|---|---|
| B1 process with unsent edits | Store `RunExclusiveAsync` + ParamRow notifies immediately |
| B2 edits lost switching file | `RefreshProject` saves first; merge skips registered edits |
| B3 delete keeps datasets | Session disposed on delete |
| B8 loader stuck | Busy counter with `try/finally` |
| B9 save JSON cancel | Dialog moved to the view, empty path handled |
| B10 import with stale ids | Files matched by path |
| B11 settings missing during refresh | No removal before reload |
| B12 data-layer NREs | Null-safe `NotifyFileSelected`, `GetCurrentFileSettings`, `ProcessFile`, home `OpenProject` |
| R1 detached instance in `ProjectUpdated` | Store merges, event carries the cached instance |
| R3 `TotalPoints` not merged | `File.UpdateFrom` |
| R4 settings cache swaps objects | `Settings.UpdateFrom` + session merge |
| R5 lost update | Store compares sent vs current fingerprint |
| R6 list replaced/exposed | Store merges; `GetProjectList` returns a copy |
