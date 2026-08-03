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
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using Newtonsoft.Json;
using System.Text;
using System.IO;

namespace Astrovisio
{

    public class APIManager : MonoBehaviour
    {
        public static APIManager Instance;

        private void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
                DontDestroyOnLoad(gameObject);
            }
            else
            {
                Destroy(gameObject);
            }
        }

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

        private async Task<UnityWebRequest> SendWebRequestAsync(UnityWebRequest request)
        {
            var operation = request.SendWebRequest();
            while (!operation.isDone)
            {
                await Task.Yield();
            }
            return request;
        }

        private static string DescribeError(UnityWebRequest request)
        {
            string detail = $"HTTP {request.responseCode}: {request.error}";
            if (request.downloadedBytes > 0)
            {
                detail += $" (received {request.downloadedBytes} bytes)";
            }
            return detail;
        }

        /// <summary>
        /// Returns the response body only when the server declared it as text, clamped
        /// in length. Reading downloadHandler.text on a failed binary download decodes
        /// the partially received MessagePack bytes as UTF-8, producing a string of
        /// millions of characters that makes the UI text layout throw OutOfMemory.
        /// </summary>
        private static string SafeResponseText(UnityWebRequest request)
        {
            string contentType = request.GetResponseHeader("Content-Type");
            bool isTextual = !string.IsNullOrEmpty(contentType)
                && (contentType.StartsWith("text/") || contentType.Contains("json"));
            if (!isTextual)
            {
                return null;
            }

            string body = request.downloadHandler?.text;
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

        public async Task ReadProject(
            int projectId,
            Action<Project> onSuccess,
            Action<string> onError = null)
        {
            string url = APIEndpoints.GetProject(projectId);
            using (UnityWebRequest request = UnityWebRequest.Get(url))
            {
                await SendWebRequestAsync(request);

                if (request.result != UnityWebRequest.Result.Success)
                {
                    onError?.Invoke(request.error);
                }
                else
                {
                    try
                    {
                        Project project = JsonConvert.DeserializeObject<Project>(request.downloadHandler.text);
                        onSuccess?.Invoke(project);
                    }
                    catch (Exception ex)
                    {
                        onError?.Invoke(ex.Message);
                    }
                }
            }
        }

        public async Task ReadProjects(
            Action<List<Project>> onSuccess,
            Action<string> onError = null)
        {
            string url = APIEndpoints.GetProjects();
            using (UnityWebRequest request = UnityWebRequest.Get(url))
            {
                await SendWebRequestAsync(request);

                if (request.result != UnityWebRequest.Result.Success)
                {
                    onError?.Invoke(request.error);
                }
                else
                {
                    string jsonResponse = request.downloadHandler.text;
                    Debug.Log($"[ReadProjects] JSON Response: {jsonResponse}");

                    try
                    {
                        List<Project> projects = JsonConvert.DeserializeObject<List<Project>>(jsonResponse);
                        onSuccess?.Invoke(projects);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"[ReadProjects] JSON Deserialization failed: {ex.Message}");
                        onError?.Invoke("Deserialization error: " + ex.Message);
                    }
                }
            }
        }

        public async Task CreateNewProject(
            CreateProjectRequest req,
            Action<Project> onSuccess,
            Action<string> onError = null)
        {
            string url = APIEndpoints.CreateProject();
            string json = JsonConvert.SerializeObject(req);

            // Debug.Log("Creating project: " + json);

            using (UnityWebRequest request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
            {
                byte[] bodyRaw = Encoding.UTF8.GetBytes(json);
                request.uploadHandler = new UploadHandlerRaw(bodyRaw);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");

                await SendWebRequestAsync(request);

                if (request.result != UnityWebRequest.Result.Success && request.responseCode != 201)
                {
                    onError?.Invoke(request.error);
                }
                else
                {
                    try
                    {
                        Project createdProject = JsonConvert.DeserializeObject<Project>(request.downloadHandler.text);
                        onSuccess?.Invoke(createdProject);
                    }
                    catch (Exception ex)
                    {
                        onError?.Invoke(ex.Message);
                    }
                }
            }
        }

        public async Task UpdateProject(
            int projectId,
            UpdateProjectRequest req,
            Action<Project> onSuccess,
            Action<string> onError = null)
        {
            string url = APIEndpoints.GetProject(projectId);
            string json = JsonConvert.SerializeObject(req);
            Debug.Log($"[APIManager] PUT {url} - Payload: {json}");

            using (UnityWebRequest request = UnityWebRequest.Put(url, json))
            {
                request.SetRequestHeader("Content-Type", "application/json");
                await SendWebRequestAsync(request);

                if (request.result != UnityWebRequest.Result.Success)
                {
                    onError?.Invoke(request.error);
                }
                else
                {
                    try
                    {
                        Project updated = JsonConvert.DeserializeObject<Project>(request.downloadHandler.text);
                        onSuccess?.Invoke(updated);
                    }
                    catch (Exception ex)
                    {
                        onError?.Invoke(ex.Message);
                    }
                }
            }
        }

        public async Task DeleteProject(
            int projectId,
            Action onSuccess,
            Action<string> onError = null)
        {
            string url = APIEndpoints.DeleteProject(projectId);

            using (UnityWebRequest request = UnityWebRequest.Delete(url))
            {
                await SendWebRequestAsync(request);

                if (request.result != UnityWebRequest.Result.Success)
                {
                    onError?.Invoke(request.error);
                }
                else
                {
                    onSuccess?.Invoke();
                }
            }
        }

        public async Task DuplicateProject(
            int projectId,
            DuplicateProjectRequest req,
            Action<Project> onSuccess,
            Action<string> onError = null)
        {
            string url = APIEndpoints.DuplicateProject(projectId);

            string jsonPayload = JsonConvert.SerializeObject(req);
            byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonPayload);

            using (UnityWebRequest request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
            {
                request.uploadHandler = new UploadHandlerRaw(bodyRaw);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");

                await SendWebRequestAsync(request);

                if (request.result != UnityWebRequest.Result.Success)
                {
                    onError?.Invoke(request.error);
                }
                else
                {
                    try
                    {
                        Project duplicated = JsonConvert.DeserializeObject<Project>(request.downloadHandler.text);
                        onSuccess?.Invoke(duplicated);
                    }
                    catch (Exception ex)
                    {
                        onError?.Invoke("Deserialization failed: " + ex.Message);
                    }
                }
            }
        }

        public async Task<int?> ProcessFile(
            int projectId,
            int fileId,
            Action<string> onError = null)
        {
            string url = APIEndpoints.ProcessFile(projectId, fileId);

            // Debug.Log($"[APIManager] POST {url}");

            using (UnityWebRequest request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
            {
                request.uploadHandler = new UploadHandlerRaw(Array.Empty<byte>());
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");

                await SendWebRequestAsync(request);
                string raw = request.downloadHandler.text;
                // Debug.Log($"[APIManager] Raw response: {raw}");

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError($"[APIManager] Error POST: {request.error}");
                    onError?.Invoke(string.IsNullOrEmpty(raw) ? request.error : raw);
                    return null;
                }

                try
                {
                    JobResponse jobResponse = JsonConvert.DeserializeObject<JobResponse>(raw);
                    // Debug.Log($"[APIManager] Received job_id: {jobResponse?.JobID}");
                    return jobResponse?.JobID;
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[APIManager] Deserialization failed: {ex.Message}");
                    onError?.Invoke("Deserialization failed: " + ex.Message);
                    return null;
                }
            }
        }

        public async Task<DataPack> GetProcessedFile(int projectId, int fileId)
        {
            string url = APIEndpoints.GetProcessedFile(projectId, fileId);
            string tempFile = Path.Combine(
                Path.GetTempPath(),
                $"processed_{projectId}_{fileId}_{Guid.NewGuid():N}.bin"
            );

            try
            {
                using (UnityWebRequest request = UnityWebRequest.Get(url))
                {
                    request.downloadHandler = new DownloadHandlerFile(tempFile);
                    request.timeout = DownloadTimeoutSeconds;

                    await SendWebRequestAsync(request);

                    if (request.result != UnityWebRequest.Result.Success)
                    {
                        throw new Exception(DescribeError(request));
                    }
                }

                return await Task.Run(() => DataPackReader.ReadFile(tempFile));
            }
            finally
            {
                DeleteTempFile(tempFile);
            }
        }


        public async Task UpdateFile(
            int projectId,
            int fileId,
            UpdateFileRequest req,
            Action<File> onSuccess,
            Action<string> onError = null)
        {
            string url = APIEndpoints.UpdateFile(projectId, fileId);
            string json = JsonConvert.SerializeObject(req);

            // Debug.Log($"[APIManager] PUT {url} - Payload: {json}");
            // string savedPath = DebugUtility.SaveJson("PUT", json, pretty: true);


            using (UnityWebRequest request = UnityWebRequest.Put(url, json))
            {
                request.SetRequestHeader("Content-Type", "application/json");
                await SendWebRequestAsync(request);

                if (request.result != UnityWebRequest.Result.Success)
                {
                    onError?.Invoke(request.error);
                }
                else
                {
                    try
                    {
                        // string savedPath = DebugUtility.SaveJson("PUT_UpdateFILE", request.downloadHandler.text, pretty: true);
                        File updatedFile = JsonConvert.DeserializeObject<File>(request.downloadHandler.text);
                        onSuccess?.Invoke(updatedFile);
                    }
                    catch (Exception ex)
                    {
                        onError?.Invoke(ex.Message);
                    }
                }
            }
        }

        public async Task ReplaceProjectFiles(
            int projectId,
            ReplaceProjectFilesRequest req)
        {
            if (req == null || req.Paths == null || req.Paths.Length == 0)
                Debug.LogWarning("[APIManager] ReplaceProjectFiles called with empty request/paths.");

            string url = APIEndpoints.UpdateProjectFiles(projectId);
            string json = JsonConvert.SerializeObject(req);
            byte[] bodyRaw = Encoding.UTF8.GetBytes(json);

            Debug.Log($"[APIManager] PUT {url} - Payload: {json}");

            using (UnityWebRequest request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPUT))
            {
                request.uploadHandler = new UploadHandlerRaw(bodyRaw);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");

                await SendWebRequestAsync(request);

                long status = request.responseCode;
                string body = request.downloadHandler?.text;
                bool success = request.result == UnityWebRequest.Result.Success;

                if (!success)
                {
                    Debug.LogError($"[APIManager] Error PUT ReplaceProjectFiles: {request.error} | Status: {status}\nBody: {body}");
                    throw new Exception($"PUT failed ({status}): {request.error}");
                }

                Debug.Log($"[APIManager] ReplaceProjectFiles OK. Status: {status}\nBody: {body}");
            }
        }




        public async Task GetSettings(
            int projectId,
            int fileId,
            Action<Settings> onSuccess,
            Action<string> onError = null)
        {
            string url = APIEndpoints.GetSettings(projectId, fileId);
            // Debug.Log($"[APIManager] GET {url}");

            using (UnityWebRequest request = UnityWebRequest.Get(url))
            {
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Accept", "application/json");

                await SendWebRequestAsync(request);

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError($"[APIManager] Error GET Settings: {request.error}");
                    onError?.Invoke(request.downloadHandler?.text ?? request.error);
                    return;
                }

                try
                {
                    string json = request.downloadHandler.text;

                    // // Debug Json
                    // string filePath = Path.Combine(
                    //     Application.persistentDataPath,
                    //     $"GET_settings_project_{projectId}_file_{fileId}.json"
                    // );
                    // Debug.Log($"Settings file path: {filePath}");

                    // try
                    // {
                    //     System.IO.File.WriteAllText(filePath, json);
                    //     Debug.Log($"[APIManager] Settings JSON written to file: {filePath}");
                    // }
                    // catch (Exception ex)
                    // {
                    //     Debug.LogError($"[APIManager] Failed to write Settings JSON to file: {ex.Message}");
                    // }

                    Settings settings = JsonConvert.DeserializeObject<Settings>(json);
                    onSuccess?.Invoke(settings);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[APIManager] Deserialization failed (Settings): {ex.Message}");
                    onError?.Invoke("Deserialization failed: " + ex.Message);
                }
            }
        }

        public async Task UpdateSettings(
            int projectId,
            int fileId,
            UpdateSettingsRequest req,
            Action<Settings> onSuccess,
            Action<string> onError = null)
        {
            if (req == null || req.Variables == null || req.Variables.Count == 0)
            {
                Debug.LogWarning("[APIManager] UpdateSettings called with empty request/variables.");
            }

            string url = APIEndpoints.UpdateSettings(projectId, fileId);
            string json = JsonConvert.SerializeObject(req, new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore
            });

            // // Debug Json
            // string filePath = Path.Combine(
            //     Application.persistentDataPath,
            //     $"UPDATE_settings_project_{projectId}_file_{fileId}.json"
            // );
            // Debug.Log($"Settings file path: {filePath}");

            // try
            // {
            //     System.IO.File.WriteAllText(filePath, json);
            //     Debug.Log($"[APIManager] Settings JSON written to file: {filePath}");
            // }
            // catch (Exception ex)
            // {
            //     Debug.LogError($"[APIManager] Failed to write Settings JSON to file: {ex.Message}");
            // }

            using (UnityWebRequest request = UnityWebRequest.Put(url, json))
            {
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");

                await SendWebRequestAsync(request);

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError($"[APIManager] Error PUT Settings: {request.error}");
                    onError?.Invoke(request.downloadHandler?.text ?? request.error);
                    return;
                }

                try
                {
                    string body = request.downloadHandler.text;
                    if (string.IsNullOrWhiteSpace(body))
                    {
                        onSuccess?.Invoke(new Settings { Variables = req.Variables });
                        return;
                    }

                    Settings updated = JsonConvert.DeserializeObject<Settings>(body);
                    onSuccess?.Invoke(updated);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[APIManager] Deserialization failed (UpdateSettings): {ex.Message}");
                    onError?.Invoke("Deserialization failed: " + ex.Message);
                }
            }
        }


        public async Task<FileHistogram> GetHistogram(
            int projectId,
            int fileId)
        {
            string url = APIEndpoints.GetHistogram(projectId, fileId);

            using (UnityWebRequest request = UnityWebRequest.Get(url))
            {
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Accept", "application/json");

                await SendWebRequestAsync(request);

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError($"[APIManager] Error GET Histogram: {request.error}");
                    return null;
                }

                try
                {
                    string json = request.downloadHandler.text;
                    if (string.IsNullOrWhiteSpace(json))
                    {
                        Debug.LogError("[APIManager] Empty JSON for Histogram.");
                        return null;
                    }

                    FileHistogram fileHistogram = JsonConvert.DeserializeObject<FileHistogram>(json);
                    return fileHistogram;
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[APIManager] Deserialization failed (Histogram): {ex.Message}\nJSON: {request.downloadHandler.text}");
                    return null;
                }
            }
        }



        public async Task<JobStatusResponse> GetJobProgress(
            int jobID,
            Action<string> onError = null)
        {
            string url = APIEndpoints.GetJobProgress(jobID);
            // Debug.Log($"[APIManager] GET {url}");

            using (UnityWebRequest request = UnityWebRequest.Get(url))
            {
                request.SetRequestHeader("Content-Type", "application/json");

                await SendWebRequestAsync(request);

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError($"[APIManager] Error GET JobStatus: {DescribeError(request)}"); // Err
                    onError?.Invoke(SafeResponseText(request) ?? DescribeError(request));
                    return null;
                }

                // Debug.Log($"[APIManager] Job Status Raw response: {request.downloadHandler.text}");

                try
                {
                    string json = request.downloadHandler.text;
                    // Debug.Log(json);
                    JobStatusResponse jobStatusResponse = JsonConvert.DeserializeObject<JobStatusResponse>(json);
                    return jobStatusResponse;
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[APIManager] Failed to parse job result: {ex.Message}");
                    onError?.Invoke("Deserialization or parsing failed: " + ex.Message);
                    return null;
                }
            }
        }

        public async Task<DataPack> GetJobResult(
            int jobID,
            Action<string> onError = null)
        {
            string url = APIEndpoints.GetJobResult(jobID);
            // Debug.Log($"[APIManager] GET {url}");

            const int maxRetries = 3;
            const int retryDelayMs = 2000;

            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                string tempFile = Path.Combine(
                    Path.GetTempPath(),
                    $"jobresult_{jobID}_{Guid.NewGuid():N}.bin"
                );

                try
                {
                    using (UnityWebRequest request = UnityWebRequest.Get(url))
                    {
                        // Downloaded to disk rather than to a buffer: the payload is
                        // hundreds of megabytes, and keeping it in memory on top of the
                        // parsed DataPack doubles the peak.
                        request.downloadHandler = new DownloadHandlerFile(tempFile);
                        request.timeout = DownloadTimeoutSeconds;

                        await SendWebRequestAsync(request);

                        // Debug.Log($"Attempt {attempt}");

                        if (request.result != UnityWebRequest.Result.Success)
                        {
                            Debug.LogError($"[APIManager] Error GET (attempt {attempt}): {DescribeError(request)}");

                            if (attempt == maxRetries)
                            {
                                onError?.Invoke(SafeResponseText(request) ?? DescribeError(request));
                                return null;
                            }

                            await Task.Delay(retryDelayMs);
                            continue;
                        }
                    }

                    try
                    {
                        DataPack processedData = await Task.Run(() => DataPackReader.ReadFile(tempFile));
                        // Debug.Log($"[APIManager] Received {processedData.RowCount} rows, {processedData.ColumnCount} columns.");
                        return processedData;
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"[APIManager] Failed to read datapack: {ex.Message}");
                        onError?.Invoke("Failed to read datapack: " + ex.Message);
                        return null;
                    }
                }
                finally
                {
                    DeleteTempFile(tempFile);
                }
            }

            onError?.Invoke("Unknown error");
            return null;
        }

    }

}
