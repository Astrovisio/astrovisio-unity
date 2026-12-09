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
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System;
using CatalogData;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Astrovisio
{
    public class BotManager : MonoBehaviour
    {
        private const string ColormapMapping = "Colormap";
        private const string OpacityMapping = "Opacity";
        private const string ReportFileName = "AutoProcessReport.txt";
        private const int ProgressLogEvery = 25;

        [Header("Dependencies")]
        [SerializeField] private ProjectManager projectManager;

        [Header("Auto move to next reel")]
        [SerializeField] private bool isAutoNextReelEnabled;
        [SerializeField] private float interval = 1.5f;

        [Header("Auto process files - axes")]
        [SerializeField] private string xParamName = "x";
        [SerializeField] private string yParamName = "y";
        [SerializeField] private string zParamName = "z";

        [Header("Auto process files - colormap")]
        [SerializeField] private string colormapParamName = "vel-0";
        [SerializeField] private double colormapParamMin = 0;
        [SerializeField] private double colormapParamMax = 1;
        [SerializeField] private ColorMapEnum colormap = ColorMapEnum.Autumn;
        [SerializeField] private ScalingType colormapScaling = ScalingType.Linear;
        [SerializeField] private bool colormapInvert;

        [Header("Auto process files - opacity")]
        [SerializeField] private string opacityParamName = "vel-1";
        [SerializeField] private double opacityParamMin = 0;
        [SerializeField] private double opacityParamMax = 1;
        [SerializeField] private ScalingType opacityScaling = ScalingType.Linear;
        [SerializeField] private bool opacityInvert;

        [Header("Auto process files - run")]
        [SerializeField] private float noise;
        [SerializeField] private int maxConcurrency = 6;
        [Tooltip("Wait for each file's processing job before taking the next one. Keeps the number " +
                 "of jobs running on the server down to maxConcurrency, and makes the run finish " +
                 "only once everything is actually processed. Turn off to just fire and forget.")]
        [SerializeField] private bool waitForProcessing = true;
        [SerializeField] private int jobPollIntervalMs = 1000;

        // === Live state, read by BotManagerEditor ===
        public bool IsRunning { get; private set; }
        public bool CancelRequested { get; private set; }
        public int TotalFiles { get; private set; }
        public int InFlightCount { get; private set; }
        public string LastError { get; private set; }
        public string ReportPath { get; private set; }

        /// <summary>One entry per file of the run; null for a file not finished yet.</summary>
        public IReadOnlyList<FileReport> Reports => reports ?? Array.Empty<FileReport>();

        public int DoneCount => CountReports(r => true);
        public int MissingParamsCount => CountReports(r => r.MissingParams.Count > 0);

        public int Count(FileOutcome outcome)
        {
            return CountReports(r => r.Outcome == outcome);
        }

        private int CountReports(Predicate<FileReport> match)
        {
            int count = 0;
            foreach (FileReport report in Reports)
            {
                if (report != null && match(report))
                {
                    count++;
                }
            }
            return count;
        }

        private FileReport[] reports;
        private CancellationTokenSource cancellation;

        /// <summary>
        /// Asks the running batch to stop after the files currently in flight. Already saved
        /// files keep their parameters: only the remaining queue is dropped.
        /// </summary>
        public void RequestCancel()
        {
            if (IsRunning)
            {
                CancelRequested = true;
                cancellation?.Cancel();
            }
        }

        private void Start()
        {
            StartCoroutine(NextReelRoutine());
        }

        private IEnumerator NextReelRoutine()
        {
            while (true)
            {
                if (isAutoNextReelEnabled)
                {
                    NextReel();
                }

                yield return new WaitForSeconds(interval);
            }
        }

        private void NextReel()
        {
            Project project = projectManager.GetCurrentProject();
            if (project == null) return;

            RenderManager.Instance.RenderReelNext(project.Id);

            File file = projectManager.TryGetSession(project.Id, out ProjectSession session) ? session.CurrentFile : null;
            if (file == null) return;

            SettingsManager.Instance.SetSettings(project.Id, file.Id);
        }

        /// <summary>
        /// Applies the configured axes and colormap/opacity mappings to every file of the current
        /// project and persists both to the server, then - when <c>waitForProcessing</c> is on -
        /// waits for each file's processing job. Nothing is ever downloaded here.
        /// Failures are collected and reported instead of aborting the run.
        /// </summary>
        public async Task AutoProcessFiles()
        {
            Project project = projectManager.GetCurrentProject();
            if (project == null)
            {
                Debug.LogWarning("[BotManager] Current project is null.");
                return;
            }

            List<File> files = project.Files;
            if (files == null || files.Count == 0)
            {
                Debug.LogWarning("[BotManager] Current project has no files.");
                return;
            }

            ResetProgress(files.Count);

            // Fixed pool of workers pulling from a shared index. Everything stays on the Unity
            // main thread (UnityWebRequest requires it), so the counters need no locking.
            int nextIndex = 0;
            int completed = 0;
            int workerCount = Mathf.Clamp(maxConcurrency, 1, files.Count);
            Task[] workers = new Task[workerCount];

            async Task Worker()
            {
                while (!CancelRequested)
                {
                    int index = nextIndex++;
                    if (index >= files.Count)
                    {
                        return;
                    }

                    InFlightCount++;
                    try
                    {
                        reports[index] = await ProcessOne(project, files[index]);
                    }
                    finally
                    {
                        InFlightCount--;
                    }

                    completed++;
                    if (completed % ProgressLogEvery == 0)
                    {
                        Debug.Log($"[BotManager] {completed}/{files.Count} files done.");
                    }
                }
            }

            try
            {
                for (int i = 0; i < workerCount; i++)
                {
                    workers[i] = Worker();
                }

                await Task.WhenAll(workers);
            }
            finally
            {
                IsRunning = false;
            }

            // The saves marked every file unprocessed locally and nothing read the jobs' outcome
            // back: reload so the app shows what the server now has.
            await projectManager.RefreshProject(project.Id);

            LogAndWriteReport(project, reports);
        }

        private void ResetProgress(int fileCount)
        {
            IsRunning = true;
            CancelRequested = false;
            cancellation?.Dispose();
            cancellation = new CancellationTokenSource();
            TotalFiles = fileCount;
            reports = new FileReport[fileCount];
            InFlightCount = 0;
            LastError = null;
            ReportPath = null;
        }

        /// <summary>
        /// Runs the full per-file pipeline. Never throws: any failure is returned in the report.
        /// </summary>
        private async Task<FileReport> ProcessOne(Project project, File file)
        {
            FileReport report = new FileReport(file != null ? file.Name : "<null>");

            if (file == null)
            {
                report.Error = "File is null.";
                return report;
            }

            try
            {
                if (!ApplyAxes(file, report))
                {
                    return report;
                }

                // Throws on failure: going on would patch the old render rows and report OK.
                await projectManager.SaveFileOrThrow(project.Id, file);

                Settings settings = await EnsureRenderSettings(project.Id, file, report);
                if (settings == null)
                {
                    Fail(report, "No render settings on the server after requesting processing.");
                    return report;
                }

                PatchSettings(settings, report);

                await SettingsManager.Instance.UpdateSettings(project.Id, file.Id, settings);

                report.Saved = true;

                if (waitForProcessing && report.JobId.HasValue)
                {
                    await WaitForJob(report);
                }
            }
            catch (Exception ex)
            {
                Fail(report, ApiException.Describe(ex));
            }

            return report;
        }

        private void Fail(FileReport report, string message)
        {
            report.Error = message;
            LastError = $"{report.FileName}: {message}";
            Debug.LogError($"[BotManager] '{report.FileName}' failed: {message}");
        }

        /// <summary>
        /// Polls the file's processing job until it is done or failed. Only the status is read -
        /// the processed dataset is never downloaded - so this costs one small request per tick
        /// while keeping the number of jobs alive on the server down to the worker count.
        /// </summary>
        private async Task WaitForJob(FileReport report)
        {
            try
            {
                await projectManager.WaitForProcessingJob(
                    report.JobId.Value,
                    Mathf.Max(100, jobPollIntervalMs),
                    status => report.JobProgress = status.Progress,
                    cancellation.Token);

                report.Processed = true;
            }
            catch (OperationCanceledException)
            {
                report.AddWarning("cancelled while waiting for its processing job.");
            }
            catch (Exception ex)
            {
                Fail(report, ApiException.Describe(ex));
            }
        }

        /// <summary>
        /// Selects every variable, resets the axes and re-assigns them by name.
        /// Processing thresholds are opened to the full range of each variable.
        /// </summary>
        /// <returns>
        /// False, with the file failed and left untouched, when an axis variable is missing:
        /// such a file cannot be rendered, so it is neither saved nor processed.
        /// </returns>
        private bool ApplyAxes(File file, FileReport report)
        {
            foreach ((string axis, string name) in new[] { ("x", xParamName), ("y", yParamName), ("z", zParamName) })
            {
                if (file.Variables.Find(v => v.Name == name) == null)
                {
                    report.MissingParams.Add($"{axis} axis '{name}'");
                }
            }

            if (report.MissingParams.Count > 0)
            {
                Fail(report, $"missing {string.Join(", ", report.MissingParams)}: not renderable, left unprocessed.");
                return false;
            }

            foreach (Variable variable in file.Variables)
            {
                variable.Selected = true;

                variable.XAxis = false;
                variable.YAxis = false;
                variable.ZAxis = false;

                variable.XAxis = variable.Name == xParamName;
                variable.YAxis = !variable.XAxis && variable.Name == yParamName;
                variable.ZAxis = !variable.XAxis && !variable.YAxis && variable.Name == zParamName;

                variable.ThrMinSel = variable.ThrMin;
                variable.ThrMaxSel = variable.ThrMax;
            }

            return true;
        }

        /// <summary>
        /// Returns the render settings the server holds for the file, requesting processing first
        /// when it has none. Returns null when even that does not produce any.
        /// </summary>
        /// <remarks>
        /// The render rows only ever come from POST .../process, and PUT .../file deletes them,
        /// so the file has to be resubmitted before its render settings can be written. Only the
        /// submission is needed here: the job runs server side and nothing is downloaded.
        /// </remarks>
        private async Task<Settings> EnsureRenderSettings(int projectId, File file, FileReport report)
        {
            // Only a processed file can skip processing: render rows can outlive a job that
            // failed after creating them, and the file would then be reported OK unprocessed.
            Settings settings = file.Processed ? await TryGetSettings(projectId, file) : null;

            if (HasVariables(settings))
            {
                return settings;
            }

            report.JobId = await projectManager.StartFileProcessing(projectId, file.Id);

            settings = await TryGetSettings(projectId, file);

            return HasVariables(settings) ? settings : null;
        }

        private static bool HasVariables(Settings settings)
        {
            return settings != null && settings.Variables != null && settings.Variables.Count > 0;
        }

        private async Task<Settings> TryGetSettings(int projectId, File file)
        {
            try
            {
                return await SettingsManager.Instance.GetSettings(projectId, file.Id);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[BotManager] GetSettings failed for '{file.Name}': {ApiException.Describe(ex)}");
                return null;
            }
        }

        /// <summary>
        /// Clears every existing mapping, then applies the configured colormap and opacity
        /// mappings with their fixed thresholds. Mappings are exclusive per file, which mirrors
        /// the uniqueness rule enforced by <see cref="SettingsManager.AddSetting"/>.
        /// </summary>
        private void PatchSettings(Settings settings, FileReport report)
        {
            foreach (Setting setting in settings.Variables)
            {
                setting.Mapping = null;
            }

            Setting colormapSetting = ResolveSetting(settings, colormapParamName, "colormap", report);
            if (colormapSetting != null)
            {
                colormapSetting.Mapping = ColormapMapping;
                colormapSetting.Colormap = colormap.ToString();
                colormapSetting.Scaling = colormapScaling.ToString();
                colormapSetting.InvertMapping = colormapInvert;
                colormapSetting.ThrMinSel = colormapParamMin;
                colormapSetting.ThrMaxSel = colormapParamMax;
            }

            Setting opacitySetting = ResolveSetting(settings, opacityParamName, "opacity", report);
            if (opacitySetting != null)
            {
                opacitySetting.Mapping = OpacityMapping;
                opacitySetting.Scaling = opacityScaling.ToString();
                opacitySetting.InvertMapping = opacityInvert;
                opacitySetting.ThrMinSel = opacityParamMin;
                opacitySetting.ThrMaxSel = opacityParamMax;
            }

            settings.Noise = noise;
        }

        /// <summary>
        /// Finds the setting the server returned for <paramref name="paramName"/>. Returns null -
        /// leaving the file saved without that mapping - when there is none: a name the server did
        /// not return has no render row behind it, and PUT .../render answers 500 on those.
        /// </summary>
        private static Setting ResolveSetting(Settings settings, string paramName, string role, FileReport report)
        {
            if (string.IsNullOrEmpty(paramName))
            {
                return null;
            }

            foreach (Setting setting in settings.Variables)
            {
                if (setting.Name == paramName)
                {
                    return setting;
                }
            }

            report.MissingParams.Add($"{role} '{paramName}'");
            report.AddWarning($"no '{paramName}', {role} mapping skipped.");
            return null;
        }

        private static readonly (FileOutcome outcome, string title)[] OutcomeSections =
        {
            (FileOutcome.Failed, "Failed"),
            (FileOutcome.JobNotAwaited, "Job started, not awaited"),
            (FileOutcome.ProcessedNow, "Processed now"),
            (FileOutcome.AlreadyProcessed, "Already processed"),
        };

        private void LogAndWriteReport(Project project, IReadOnlyList<FileReport> reports)
        {
            string headline = CancelRequested ? "AutoProcessFiles cancelled" : "AutoProcessFiles completed";
            string summary =
                $"[BotManager] {headline} - '{project.Name}', {DoneCount}/{TotalFiles} files: " +
                $"{Count(FileOutcome.ProcessedNow)} processed now, " +
                $"{Count(FileOutcome.AlreadyProcessed)} already processed, " +
                $"{Count(FileOutcome.JobNotAwaited)} job not awaited, " +
                $"{Count(FileOutcome.Failed)} failed, " +
                $"{MissingParamsCount} with missing parameters.";

            StringBuilder builder = new StringBuilder();
            builder.AppendLine(summary);

            // One section per outcome, every file listed.
            foreach ((FileOutcome outcome, string title) in OutcomeSections)
            {
                List<FileReport> section = new List<FileReport>();
                foreach (FileReport report in reports)
                {
                    if (report != null && report.Outcome == outcome)
                    {
                        section.Add(report);
                    }
                }

                builder.AppendLine();
                builder.AppendLine($"== {title} ({section.Count}) ==");
                foreach (FileReport report in section)
                {
                    builder.AppendLine(report.ToLine());
                }
            }

            int notRun = 0;
            foreach (FileReport report in reports)
            {
                if (report == null)
                {
                    notRun++;
                }
            }
            if (notRun > 0)
            {
                builder.AppendLine();
                builder.AppendLine($"== Not run, cancelled ({notRun}) ==");
            }

            builder.AppendLine();
            builder.AppendLine($"== Missing parameters ({MissingParamsCount}) ==");
            foreach (FileReport report in reports)
            {
                if (report != null && report.MissingParams.Count > 0)
                {
                    builder.AppendLine($"{report.FileName}: {string.Join(", ", report.MissingParams)}");
                }
            }

            bool anyIssue = false;
            foreach (FileReport report in reports)
            {
                if (report != null && report.NeedsAttention)
                {
                    anyIssue = true;
                    Debug.LogWarning($"[BotManager] {report.ToLine()}");
                }
            }

            if (anyIssue || notRun > 0)
            {
                Debug.LogWarning(summary);
            }
            else
            {
                Debug.Log(summary);
            }

            string path = System.IO.Path.Combine(Application.persistentDataPath, ReportFileName);
            try
            {
                System.IO.File.WriteAllText(path, builder.ToString());
                ReportPath = path;
                Debug.Log($"[BotManager] Report written to {path}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[BotManager] Could not write report to {path}: {ex.Message}");
            }
        }

        public enum FileOutcome
        {
            /// <summary>Its processing job ran and finished.</summary>
            ProcessedNow,
            /// <summary>Already processed with this configuration: no job needed.</summary>
            AlreadyProcessed,
            /// <summary>A job was started but not waited for (waiting off, or cancelled).</summary>
            JobNotAwaited,
            Failed
        }

        public class FileReport
        {
            public readonly string FileName;
            public readonly List<string> Warnings = new();
            /// <summary>Configured parameter names the file does not have, e.g. "colormap 'vel-0'".</summary>
            public readonly List<string> MissingParams = new();
            public string Error;
            public bool Saved;
            public bool Processed;
            public int? JobId;
            public float JobProgress;

            public FileReport(string fileName)
            {
                FileName = fileName;
            }

            public FileOutcome Outcome
            {
                get
                {
                    if (Error != null) return FileOutcome.Failed;
                    if (Processed) return FileOutcome.ProcessedNow;
                    if (JobId.HasValue) return FileOutcome.JobNotAwaited;
                    return FileOutcome.AlreadyProcessed;
                }
            }

            /// <summary>Failed, or saved with warnings (e.g. a mapping parameter missing).</summary>
            public bool NeedsAttention => Outcome == FileOutcome.Failed || Warnings.Count > 0;

            public void AddWarning(string warning)
            {
                Warnings.Add(warning);
            }

            public string ToLine()
            {
                string status = Outcome == FileOutcome.Failed ? "FAIL" : (Warnings.Count > 0 ? "WARN" : " OK ");
                string job = JobId.HasValue
                    ? $" job {JobId} {(Processed ? "done" : $"{JobProgress:P0}")}"
                    : " no job";
                string detail = Error ?? string.Join(" | ", Warnings);
                return string.IsNullOrEmpty(detail)
                    ? $"[{status}] {FileName} -{job}"
                    : $"[{status}] {FileName} -{job} - {detail}";
            }
        }

    }

#if UNITY_EDITOR

    [CustomEditor(typeof(BotManager))]
    public class BotManagerEditor : Editor
    {
        private bool _isRunning;
        private bool _showIssues = true;
        private Vector2 _issuesScroll;

        public override bool RequiresConstantRepaint()
        {
            return Application.isPlaying && ((BotManager)target).IsRunning;
        }

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            BotManager botManager = (BotManager)target;

            GUILayout.Space(12);
            GUILayout.Label("Actions", EditorStyles.boldLabel);

            using (new EditorGUI.DisabledScope(!Application.isPlaying || _isRunning))
            {
                if (GUILayout.Button(_isRunning ? "Auto Process Files (Running...)" : "Auto Process Files"))
                {
                    _ = RunAutoProcessFiles(botManager);
                }
            }

            using (new EditorGUI.DisabledScope(!botManager.IsRunning || botManager.CancelRequested))
            {
                if (GUILayout.Button("Stop"))
                {
                    botManager.RequestCancel();
                }
            }

            DrawStatus(botManager);
        }

        private void DrawStatus(BotManager botManager)
        {
            if (botManager.TotalFiles == 0)
            {
                return;
            }

            GUILayout.Space(12);
            GUILayout.Label("Status", EditorStyles.boldLabel);

            int total = botManager.TotalFiles;
            int done = botManager.DoneCount;
            string state = botManager.IsRunning
                ? (botManager.CancelRequested ? "Stopping..." : "Running")
                : "Idle";

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("State", state);
                EditorGUILayout.LabelField("Files in flight", botManager.InFlightCount.ToString());

                Rect doneRect = EditorGUILayout.GetControlRect();
                EditorGUI.ProgressBar(doneRect, (float)done / total, $"Files done  {done} / {total}");

                EditorGUILayout.LabelField("Processed now", botManager.Count(BotManager.FileOutcome.ProcessedNow).ToString());
                EditorGUILayout.LabelField("Already processed", botManager.Count(BotManager.FileOutcome.AlreadyProcessed).ToString());
                EditorGUILayout.LabelField("Job not awaited", botManager.Count(BotManager.FileOutcome.JobNotAwaited).ToString());
                EditorGUILayout.LabelField("Failed", botManager.Count(BotManager.FileOutcome.Failed).ToString());
                EditorGUILayout.LabelField("Missing parameters", botManager.MissingParamsCount.ToString());

                DrawIssues(botManager);

                if (!string.IsNullOrEmpty(botManager.ReportPath))
                {
                    EditorGUILayout.LabelField("Report", botManager.ReportPath);
                    if (GUILayout.Button("Open report"))
                    {
                        EditorUtility.RevealInFinder(botManager.ReportPath);
                    }
                }
            }
        }

        /// <summary>Only the files that need a look: failed, or saved with warnings.</summary>
        private void DrawIssues(BotManager botManager)
        {
            List<BotManager.FileReport> issues = new List<BotManager.FileReport>();
            foreach (BotManager.FileReport report in botManager.Reports)
            {
                if (report != null && report.NeedsAttention)
                {
                    issues.Add(report);
                }
            }

            if (issues.Count == 0)
            {
                return;
            }

            _showIssues = EditorGUILayout.Foldout(_showIssues, $"To check ({issues.Count})", true);
            if (!_showIssues)
            {
                return;
            }

            _issuesScroll = EditorGUILayout.BeginScrollView(_issuesScroll, GUILayout.MaxHeight(200));
            foreach (BotManager.FileReport report in issues)
            {
                bool failed = report.Outcome == BotManager.FileOutcome.Failed;
                string detail = failed ? report.Error : string.Join(" | ", report.Warnings);
                EditorGUILayout.HelpBox($"{report.FileName}\n{detail}", failed ? MessageType.Error : MessageType.Warning);
            }
            EditorGUILayout.EndScrollView();
        }

        private async Task RunAutoProcessFiles(BotManager botManager)
        {
            _isRunning = true;
            try
            {
                await botManager.AutoProcessFiles();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
            finally
            {
                _isRunning = false;
                Repaint();
            }
        }
    }

#endif

}
