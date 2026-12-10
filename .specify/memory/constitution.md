# Astrovisio Constitution

## Core Principles

### I. Memory Budget First (NON-NEGOTIABLE)

Astrovisio loads astrophysical catalogues with hundreds of millions of values. RAM is the
binding constraint, so every change on the data path MUST preserve these rules:

- Point data MUST be held exactly once in managed memory, column-major, as `float[][]`
  (`DataPack.ColumnValues[column][row]`). No row-major copies, no transposes, no `double`
  widening, no per-point objects or structs-of-points.
- Each column MUST be its own array so no single allocation approaches the 2 GB object limit.
- Code MUST NOT run LINQ, `ToList()`, `ToArray()`, boxing or per-point allocations over point
  data. Loops over points iterate one column at a time, sequentially.
- Derived per-point data (visibility masks, indices, KD-tree nodes) MUST be justified in the
  plan with its cost in bytes per point and reused across rebuilds when the size is unchanged.
- References to a dataset (`DataPack`, `DataContainer`, caches such as `ProjectSession`) MUST be
  dropped when the project/file is closed, so the GC can reclaim it.
- Every feature plan touching data MUST state its RAM and VRAM cost as a function of
  N (points) and C (columns), e.g. "+4·N bytes".

Rationale: a second copy of the dataset is the difference between loading and crashing;
the MessagePack → column-major datapack migration (commit 6b3b178) exists for this reason.

### II. Compact Data Formats & Small Files

- Point data MUST travel in the binary `AVD1` datapack (little-endian float32, column-major),
  read by `DataPackReader` in bounded chunks (≤ 1 MiB scratch) straight into final arrays.
- JSON/CSV/MessagePack MUST NOT be used for point data; Newtonsoft JSON is for metadata only
  (projects, files, variables, settings, histograms).
- Any change to the datapack layout MUST be made in lockstep with AstroAPI `api/datapack.py`
  and MUST bump the magic/version so stale payloads fail with a clear error.
- Downloads MUST stream to disk (`DownloadHandlerFile`), never buffer the whole payload in
  memory, and temp files MUST be deleted in a `finally` block.
- Datasets, recordings, captures and screenshots MUST NOT be committed. New assets MUST use
  compressed import settings (textures, audio) and the smallest size that renders correctly;
  large binaries need justification in the PR.

Rationale: file size drives download time, disk use and peak memory while parsing.

### III. GPU Resource Discipline

- Point clouds are rendered by vertex pulling (`Graphics.DrawProceduralNow`) from one
  `ComputeBuffer` per column; this pattern MUST be kept for point rendering.
- Every `ComputeBuffer`, `GraphicsBuffer`, `RenderTexture` or runtime `Material` MUST be
  released in one owner method (e.g. `ReleaseAllGpuResources`) called before reallocation and
  from `OnDisable`/`OnDestroy`. Buffers are resized only when N or C changes.
- Only columns that the shader actually reads SHOULD be uploaded; VRAM is budgeted like RAM.
- Rendering MUST work in single-pass stereo on Quest 2/3 via Link (both eyes verified).

### IV. Heavy Work Off the Main Thread

- Parsing, min/max scans over large data, KD-tree builds and selections MUST run off the
  Unity main thread (`Task.Run`, `Parallel.For`) and MUST accept a `CancellationToken` checked
  periodically inside long loops.
- Background code MUST NOT touch Unity APIs; it receives copied values (transforms, scales)
  captured on the main thread beforehand.
- A new load or selection MUST cancel the previous one. VR frame rate MUST NOT drop because
  of data work; progress is shown through the existing loader/toast UI.

### V. Fail Loud, With Actionable Errors

- Invalid data or state MUST throw (`InvalidDataException`, `InvalidOperationException`) with
  a message that names the cause and the fix; silent defaults that render wrong data
  (e.g. axis index 0 fallback) are forbidden.
- API failures MUST surface to the user (toast/error view) with the server response, and
  MUST NOT leave spinners or partial state behind.

### VI. Unity Project Conventions

- All project code lives in `Assets/_Astrovisio/Scripts/<Area>/` (`API`, `CatalogData`,
  `Data`, `Manager`, `Scene`, `SO`, `UI/Controllers`, `Utils`, `XR`) under namespace
  `Astrovisio` (`Astrovisio.XR` for XR). Third-party and sample folders are not edited.
- Every source file MUST start with the LGPL-3 Astrovisio header; files derived from iDaVIE
  MUST keep the derived-work header listing the original file and modifications.
- Managers are `MonoBehaviour`s wired via `[SerializeField]` and communicate through C#
  `event Action<...>`; no service locators or DI frameworks.
- New UI MUST use UI Toolkit (UXML/USS) for both desktop and XR panels. Known exception: the
  existing XR panels in `Scripts/XR/UI` (menu, inspector, reel, settings, noise, params) are uGUI
  and MAY stay so until migrated. TODO(XR_UI_TOOLKIT): migrate them to UI Toolkit.
- Comments explain *why* (memory/format/perf decisions), not *what*. New code MUST NOT add
  commented-out code or `Debug.Log` noise.
- Simplicity: no abstraction with a single implementation, no new package where a few lines
  suffice (YAGNI).

## Technology Stack & Constraints

- Unity **6000.3.30f1** (6.3 LTS), URP 17.3, XR Interaction Toolkit 3.3.2, XR Hands,
  OpenXR 1.16; target Windows PC + Meta Quest 2/3 via Quest Link. Desktop (non-VR) mode MUST
  keep working.
- After any Unity or URP upgrade, stereo point rendering MUST be verified on the headset in
  Single Pass Instanced, with the dataset drawn in both eyes, before the upgrade is merged.
  Rationale: URP 17.3 binds only the left-eye slice before `OnRenderObject`, which left the
  right eye empty until every slice was rebound (commit eb99e4a).
- Backend: AstroAPI (Docker) over HTTP, accessed only through `APIManager` / `APIEndpoints`.
- Serialization: Newtonsoft JSON (metadata), `AVD1` datapack (point data).
- Licence: LGPL-3; iDaVIE-derived code keeps its attribution (`IDAVIE_NOTICE.md`).
- Paid plugins (NSR Screen Recorder) MUST NOT be committed to `main`.

## Development Workflow & Quality Gates

- Work happens on feature branches off `main`; small, focused commits.
- Plans (`/speckit-plan`) MUST include a **Memory & File-Size Impact** section: RAM, VRAM,
  disk/transfer cost in terms of N and C, and peak vs. steady-state memory during load.
- Changes on the data path MUST be verified in the Editor with a large reference dataset
  and the Memory Profiler (snapshot before/after load and after close: no leaked dataset,
  no leaked GPU buffers). Results go in the PR description.
- VR-affecting changes MUST be checked on a headset (both eyes, frame rate stable).
- Non-trivial pure logic (parsers, format readers, math) SHOULD carry a minimal EditMode test.

## Governance

This constitution supersedes other practices. Every spec, plan and PR MUST be checked
against it; violations need an explicit, written justification in the plan's complexity
tracking, or the change is rejected.

Amendments are made via `/speckit-constitution`, reviewed in a PR, and versioned with
semantic versioning: MAJOR for removing/redefining a principle, MINOR for adding a principle
or materially expanding guidance, PATCH for wording fixes. `README.md` remains the runtime
setup guide.

**Version**: 1.1.0 | **Ratified**: 2026-12-01 | **Last Amended**: 2026-12-09
