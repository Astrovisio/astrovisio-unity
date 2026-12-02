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
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;

namespace Astrovisio
{
    /// <summary>
    /// Client of the Astrovisio backend. Every call returns the parsed answer or throws an
    /// <see cref="ApiException"/> whose message can be shown to the user.
    /// </summary>
    /// <remarks>
    /// Main thread only: UnityWebRequest has to be created and polled there.
    /// </remarks>
    public class APIManager : MonoBehaviour
    {
        private const string JobDone = "done";
        private const string JobError = "error";
        private const int MaxJobPollFailures = 10;
        private const int JobResultAttempts = 3;
        private const int JobResultRetryDelayMs = 2000;
        private const int MaxErrorBodyLength = 500;

        /// <summary>
        /// Whole-request budget for a processed-file download, in seconds.
        /// </summary>
        /// <remarks>
        /// UnityWebRequest.timeout caps the entire request, body included, not just
        /// the connect or idle phase. A multi-hundred-megabyte payload over a slow
        /// volume needs minutes, so a small value here aborts every large download.
        /// </remarks>
        private const int DownloadTimeoutSeconds = 600;

        private static readonly JsonSerializerSettings OmitNulls = new JsonSerializerSettings
        {
            NullValueHandling = NullValueHandling.Ignore
        };

        // === Projects ===

        public Task<List<Project>> ReadProjects()
        {
            return SendJson<List<Project>>(UnityWebRequest.kHttpVerbGET, APIEndpoints.GetProjects());
        }

        public Task<Project> ReadProject(int projectId)
        {
            return SendJson<Project>(UnityWebRequest.kHttpVerbGET, APIEndpoints.GetProject(projectId));
        }

        public Task<Project> CreateProject(CreateProjectRequest request)
        {
            return SendJson<Project>(UnityWebRequest.kHttpVerbPOST, APIEndpoints.CreateProject(), JsonConvert.SerializeObject(request));
        }

        /// <remarks>Given an <see cref="UpdateProjectOrderedRequest"/>, it also reorders the files.</remarks>
        public Task<Project> UpdateProject(int projectId, UpdateProjectRequest request)
        {
            return SendJson<Project>(UnityWebRequest.kHttpVerbPUT, APIEndpoints.UpdateProject(projectId), JsonConvert.SerializeObject(request));
        }

        public Task<Project> DuplicateProject(int projectId, DuplicateProjectRequest request)
        {
            return SendJson<Project>(UnityWebRequest.kHttpVerbPOST, APIEndpoints.DuplicateProject(projectId), JsonConvert.SerializeObject(request));
        }

        public Task DeleteProject(int projectId)
        {
            return Send(UnityWebRequest.kHttpVerbDELETE, APIEndpoints.DeleteProject(projectId));
        }

        /// <summary>Sets the project's files to exactly the given paths.</summary>
        public Task<Project> ReplaceProjectFiles(int projectId, ReplaceProjectFilesRequest request)
        {
            return SendJson<Project>(UnityWebRequest.kHttpVerbPUT, APIEndpoints.UpdateProjectFiles(projectId), JsonConvert.SerializeObject(request));
        }

        // === Files ===

        /// <remarks>
        /// The server drops the file's processed result and render settings on every update.
        /// The request is serialized before this returns, so later edits do not leak into it.
        /// </remarks>
        public Task<File> UpdateFile(int projectId, int fileId, UpdateFileRequest request)
        {
            return SendJson<File>(UnityWebRequest.kHttpVerbPUT, APIEndpoints.UpdateFile(projectId, fileId), JsonConvert.SerializeObject(request));
        }

        public Task<FileHistogram> GetHistogram(int projectId, int fileId)
        {
            return SendJson<FileHistogram>(UnityWebRequest.kHttpVerbGET, APIEndpoints.GetHistogram(projectId, fileId));
        }

        /// <summary>Downloads the dataset of a file the server has already processed.</summary>
        public Task<DataPack> GetProcessedFile(int projectId, int fileId)
        {
            return DownloadDataPack(APIEndpoints.GetProcessedFile(projectId, fileId), $"processed_{projectId}_{fileId}");
        }

        // === Render settings ===

        public Task<Settings> GetSettings(int projectId, int fileId)
        {
            return SendJson<Settings>(UnityWebRequest.kHttpVerbGET, APIEndpoints.GetSettings(projectId, fileId));
        }

        public async Task<Settings> UpdateSettings(int projectId, int fileId, UpdateSettingsRequest request)
        {
            string json = JsonConvert.SerializeObject(request, OmitNulls);
            string answer = await Send(UnityWebRequest.kHttpVerbPUT, APIEndpoints.UpdateSettings(projectId, fileId), json);

            // An empty answer means the values were stored as sent.
            return string.IsNullOrWhiteSpace(answer)
                ? new Settings { Variables = request.Variables, Noise = request.Noise }
                : Deserialize<Settings>(answer);
        }

        // === Processing jobs ===

        /// <summary>
        /// Starts processing a file and returns the job id. The server creates the file's
        /// render settings within this request.
        /// </summary>
        public async Task<int> StartProcessing(int projectId, int fileId)
        {
            JobResponse job = await SendJson<JobResponse>(UnityWebRequest.kHttpVerbPOST, APIEndpoints.ProcessFile(projectId, fileId), string.Empty);
            return job.JobID;
        }

        public Task<JobStatusResponse> GetJobStatus(int jobId)
        {
            return SendJson<JobStatusResponse>(UnityWebRequest.kHttpVerbGET, APIEndpoints.GetJobProgress(jobId));
        }

        /// <summary>
        /// Polls a job until the server reports it done, passing each status to
        /// <paramref name="onProgress"/>.
        /// </summary>
        /// <exception cref="ApiException">The job failed, or could not be reached several times in a row.</exception>
        /// <exception cref="OperationCanceledException">Cancelled through <paramref name="cancellationToken"/>.</exception>
        public async Task<JobStatusResponse> WaitForJob(
            int jobId,
            int pollIntervalMs,
            Action<JobStatusResponse> onProgress = null,
            CancellationToken cancellationToken = default)
        {
            int failures = 0;
            while (true)
            {
                await Task.Delay(pollIntervalMs, cancellationToken);

                JobStatusResponse status = await TryGetJobStatus(jobId);
                if (status == null)
                {
                    // Bounded: a vanished job or a dead server would otherwise be polled forever.
                    if (++failures >= MaxJobPollFailures)
                    {
                        throw new ApiException($"Lost contact with processing job {jobId}.");
                    }
                    continue;
                }

                failures = 0;
                onProgress?.Invoke(status);

                if (status.Status == JobDone)
                {
                    return status;
                }

                // The server also sets progress to 1 on failure, so only the status tells. An
                // unknown job comes back with an error and no status at all.
                if (status.Status == JobError || (string.IsNullOrEmpty(status.Status) && !string.IsNullOrEmpty(status.Error)))
                {
                    throw new ApiException(string.IsNullOrEmpty(status.Error) ? "Processing failed on the server." : status.Error);
                }
            }
        }

        /// <summary>Downloads the dataset a finished job produced, retrying a failed download.</summary>
        public async Task<DataPack> GetJobResult(int jobId)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return await DownloadDataPack(APIEndpoints.GetJobResult(jobId), $"jobresult_{jobId}");
                }
                catch (ApiException ex) when (attempt < JobResultAttempts)
                {
                    Debug.LogWarning($"[APIManager] Job {jobId} result, attempt {attempt} failed: {ex.Message}");
                    await Task.Delay(JobResultRetryDelayMs);
                }
            }
        }

        private async Task<JobStatusResponse> TryGetJobStatus(int jobId)
        {
            try
            {
                return await GetJobStatus(jobId);
            }
            catch (ApiException ex)
            {
                Debug.LogWarning($"[APIManager] Job {jobId} status: {ex.Message}");
                return null;
            }
        }

        // === Plumbing ===

        private static async Task<T> SendJson<T>(string method, string url, string jsonBody = null) where T : class
        {
            string answer = await Send(method, url, jsonBody);
            return Deserialize<T>(answer);
        }

        /// <returns>The body of the answer.</returns>
        private static async Task<string> Send(string method, string url, string jsonBody = null)
        {
            using (UnityWebRequest request = new UnityWebRequest(url, method))
            {
                request.downloadHandler = new DownloadHandlerBuffer();
                if (jsonBody != null)
                {
                    request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(jsonBody));
                    request.SetRequestHeader("Content-Type", "application/json");
                }

                await SendAsync(request);
                return request.downloadHandler.text;
            }
        }

        private static T Deserialize<T>(string json) where T : class
        {
            T result;
            try
            {
                result = JsonConvert.DeserializeObject<T>(json ?? string.Empty);
            }
            catch (JsonException ex)
            {
                throw new ApiException("Unreadable answer from the server: " + ex.Message, 0, ex);
            }

            return result ?? throw new ApiException("Empty answer from the server.");
        }

        private static async Task<DataPack> DownloadDataPack(string url, string tempFilePrefix)
        {
            // Downloaded to disk rather than to a buffer: the payload is hundreds of
            // megabytes, and keeping it in memory on top of the parsed DataPack doubles the peak.
            string tempFile = Path.Combine(Path.GetTempPath(), $"{tempFilePrefix}_{Guid.NewGuid():N}.bin");

            try
            {
                using (UnityWebRequest request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET, new DownloadHandlerFile(tempFile), null))
                {
                    request.timeout = DownloadTimeoutSeconds;
                    await SendAsync(request);
                }

                return await Task.Run(() => DataPackReader.ReadFile(tempFile));
            }
            finally
            {
                DeleteTempFile(tempFile);
            }
        }

        /// <summary>Sends the request and throws unless it succeeded.</summary>
        private static async Task SendAsync(UnityWebRequest request)
        {
            UnityWebRequestAsyncOperation operation = request.SendWebRequest();
            while (!operation.isDone)
            {
                await Task.Yield();
            }

            if (request.result != UnityWebRequest.Result.Success)
            {
                throw new ApiException(DescribeError(request), request.responseCode);
            }
        }

        private static string DescribeError(UnityWebRequest request)
        {
            string detail = request.responseCode > 0
                ? $"HTTP {request.responseCode}: {request.error}"
                : request.error;

            string body = SafeResponseText(request);
            return string.IsNullOrEmpty(body) ? detail : $"{detail} - {body}";
        }

        /// <summary>
        /// The answer's body, clamped in length, when the server declared it as text; null otherwise.
        /// </summary>
        /// <remarks>
        /// A file download keeps nothing in memory to read, and decoding a partly received
        /// binary payload as UTF-8 gives a string of millions of characters that makes the UI
        /// text layout run out of memory.
        /// </remarks>
        private static string SafeResponseText(UnityWebRequest request)
        {
            if (!(request.downloadHandler is DownloadHandlerBuffer))
            {
                return null;
            }

            string contentType = request.GetResponseHeader("Content-Type");
            bool isTextual = !string.IsNullOrEmpty(contentType)
                && (contentType.StartsWith("text/") || contentType.Contains("json"));
            if (!isTextual)
            {
                return null;
            }

            string body = request.downloadHandler.text;
            if (string.IsNullOrEmpty(body))
            {
                return null;
            }

            return body.Length <= MaxErrorBodyLength
                ? body
                : body.Substring(0, MaxErrorBodyLength) + "...";
        }

        private static void DeleteTempFile(string path)
        {
            try
            {
                if (System.IO.File.Exists(path))
                {
                    System.IO.File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[APIManager] Could not delete temp file '{path}': {ex.Message}");
            }
        }

    }

}
