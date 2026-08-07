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
        private const int MaxPollFailures = 10;
        private const string JobDone = "done";
        private const string JobError = "error";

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
        public int SavedCount { get; private set; }
        public int ProcessedCount { get; private set; }
        public int FailedCount { get; private set; }
        public int InFlightCount { get; private set; }
        public string LastError { get; private set; }
        public string ReportPath { get; private set; }

        /// <summary>
        /// Asks the running batch to stop after the files currently in flight. Already saved
        /// files keep their parameters: only the remaining queue is dropped.
        /// </summary>
        public void RequestCancel()
        {
            if (IsRunning)
            {
                CancelRequested = true;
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

            File file = ReelManager.Instance.GetReelCurrentFile(project.Id);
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

            FileReport[] reports = new FileReport[files.Count];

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

            LogAndWriteReport(project, reports);
        }

        private void ResetProgress(int fileCount)
        {
            IsRunning = true;
            CancelRequested = false;
            TotalFiles = fileCount;
            SavedCount = 0;
            ProcessedCount = 0;
            FailedCount = 0;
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
                ApplyAxes(file, report);
                await projectManager.UpdateFile(project.Id, file);

                Settings settings = await EnsureRenderSettings(project.Id, file, report);
                if (settings == null)
                {
                    Fail(report, "No render settings on the server after requesting processing.");
                    return report;
                }

                PatchSettings(settings, report);

                await SettingsManager.Instance.UpdateSettings(project.Id, file.Id, settings);

                report.Saved = true;
                SavedCount++;

                if (waitForProcessing && report.JobId.HasValue)
                {
                    await WaitForJob(report);
                }
            }
            catch (Exception ex)
            {
                Fail(report, ex.Message);
            }

            return report;
        }

        private void Fail(FileReport report, string message)
        {
            report.Error = message;
            LastError = $"{report.FileName}: {message}";
            FailedCount++;
            Debug.LogError($"[BotManager] '{report.FileName}' failed: {message}");
        }

        /// <summary>
        /// Polls the file's processing job until it is done or failed. Only the status is read -
        /// the processed dataset is never downloaded - so this costs one small request per tick
        /// while keeping the number of jobs alive on the server down to the worker count.
        /// </summary>
        private async Task WaitForJob(FileReport report)
        {
            int consecutiveFailures = 0;

            while (!CancelRequested)
            {
                await Task.Delay(Mathf.Max(100, jobPollIntervalMs));

                JobStatusResponse status = await projectManager.GetJobStatus(report.JobId.Value);

                if (status == null)
                {
                    // Bound the loop: without it a vanished job or a dead server spins forever.
                    if (++consecutiveFailures >= MaxPollFailures)
                    {
                        Fail(report, $"job {report.JobId} unreachable after {MaxPollFailures} attempts.");
                        return;
                    }

                    continue;
                }

                consecutiveFailures = 0;
                report.JobProgress = status.Progress;

                if (status.Status == JobDone)
                {
                    report.Processed = true;
                    ProcessedCount++;
                    return;
                }

                if (status.Status == JobError)
                {
                    Fail(report, string.IsNullOrEmpty(status.Error) ? "processing job failed." : status.Error);
                    return;
                }
            }

            report.AddWarning("cancelled while waiting for its processing job.");
        }

        /// <summary>
        /// Selects every variable, resets the axes and re-assigns them by name.
        /// Processing thresholds are opened to the full range of each variable.
        /// </summary>
        private void ApplyAxes(File file, FileReport report)
        {
            bool xFound = false;
            bool yFound = false;
            bool zFound = false;

            foreach (Variable variable in file.Variables)
            {
                variable.Selected = true;

                variable.XAxis = false;
                variable.YAxis = false;
                variable.ZAxis = false;

                if (variable.Name == xParamName)
                {
                    variable.XAxis = true;
                    xFound = true;
                }
                else if (variable.Name == yParamName)
                {
                    variable.YAxis = true;
                    yFound = true;
                }
                else if (variable.Name == zParamName)
                {
                    variable.ZAxis = true;
                    zFound = true;
                }

                variable.ThrMinSel = variable.ThrMin;
                variable.ThrMaxSel = variable.ThrMax;
            }

            if (!xFound) report.AddWarning($"x axis variable '{xParamName}' not found.");
            if (!yFound) report.AddWarning($"y axis variable '{yParamName}' not found.");
            if (!zFound) report.AddWarning($"z axis variable '{zParamName}' not found.");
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
            Settings settings = await TryGetSettings(projectId, file);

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
                Debug.LogWarning($"[BotManager] GetSettings failed for '{file.Name}': {ex.Message}");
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

            Setting colormapSetting = ResolveSetting(settings, colormapParamName, report);
            if (colormapSetting != null)
            {
                colormapSetting.Mapping = ColormapMapping;
                colormapSetting.Colormap = colormap.ToString();
                colormapSetting.Scaling = colormapScaling.ToString();
                colormapSetting.InvertMapping = colormapInvert;
                colormapSetting.ThrMinSel = colormapParamMin;
                colormapSetting.ThrMaxSel = colormapParamMax;
            }

            Setting opacitySetting = ResolveSetting(settings, opacityParamName, report);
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
        private static Setting ResolveSetting(Settings settings, string paramName, FileReport report)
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

            report.AddWarning($"'{paramName}' has no render settings on the server, mapping skipped.");
            return null;
        }

        private void LogAndWriteReport(Project project, FileReport[] reports)
        {
            int ok = 0;
            int failed = 0;
            int warned = 0;

            StringBuilder builder = new StringBuilder();
            builder.AppendLine($"AutoProcessFiles - project '{project.Name}' (id {project.Id}) - {reports.Length} files");
            builder.AppendLine();

            foreach (FileReport report in reports)
            {
                if (report == null)
                {
                    failed++;
                    builder.AppendLine("[FAIL] <not run>");
                    continue;
                }

                if (report.Error != null)
                {
                    failed++;
                }
                else
                {
                    ok++;
                }

                if (report.Warnings.Count > 0)
                {
                    warned++;
                }

                builder.AppendLine(report.ToLine());
            }

            string headline = CancelRequested ? "AutoProcessFiles cancelled" : "AutoProcessFiles completed";
            string processing = waitForProcessing
                ? $" Processing: {ProcessedCount}/{TotalFiles} jobs done."
                : " Processing jobs were left running on the server.";

            string summary = $"[BotManager] {headline}: {ok} ok, {failed} failed, {warned} with warnings.{processing}";

            if (failed > 0)
            {
                Debug.LogWarning(summary);
                foreach (FileReport report in reports)
                {
                    if (report != null && report.Error != null)
                    {
                        Debug.LogWarning($"[BotManager] FAILED '{report.FileName}': {report.Error}");
                    }
                }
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

        private class FileReport
        {
            public readonly string FileName;
            public readonly List<string> Warnings = new();
            public string Error;
            public bool Saved;
            public bool Processed;
            public int? JobId;
            public float JobProgress;

            public FileReport(string fileName)
            {
                FileName = fileName;
            }

            public void AddWarning(string warning)
            {
                Warnings.Add(warning);
            }

            public string ToLine()
            {
                string status = Error != null ? "FAIL" : (Warnings.Count > 0 ? "WARN" : " OK ");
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

        // The batch mutates its counters outside of any inspector event, so the panel has to
        // redraw on its own or it would sit frozen for the whole run.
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

        private static void DrawStatus(BotManager botManager)
        {
            if (botManager.TotalFiles == 0)
            {
                return;
            }

            GUILayout.Space(12);
            GUILayout.Label("Status", EditorStyles.boldLabel);

            int total = botManager.TotalFiles;
            int saved = botManager.SavedCount;
            int processed = botManager.ProcessedCount;
            int failed = botManager.FailedCount;

            string state = botManager.IsRunning
                ? (botManager.CancelRequested ? "Stopping..." : "Running")
                : "Idle";

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("State", state);
                EditorGUILayout.LabelField("Files in flight", botManager.InFlightCount.ToString());

                Rect savedRect = EditorGUILayout.GetControlRect();
                EditorGUI.ProgressBar(savedRect, total == 0 ? 0f : (float)saved / total, $"Params saved  {saved} / {total}");

                Rect processedRect = EditorGUILayout.GetControlRect();
                EditorGUI.ProgressBar(processedRect, total == 0 ? 0f : (float)processed / total, $"Jobs done  {processed} / {total}");

                EditorGUILayout.LabelField("Failed", failed.ToString());

                if (!string.IsNullOrEmpty(botManager.LastError))
                {
                    EditorGUILayout.HelpBox($"Last error - {botManager.LastError}", MessageType.Warning);
                }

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
