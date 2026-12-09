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
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Astrovisio
{
    /// <summary>
    /// Work against the backend failed. <see cref="Exception.Message"/> is written for the
    /// user; what the server actually said is in <see cref="Detail"/>, for the log.
    /// </summary>
    public sealed class ApiException : Exception
    {
        /// <summary>The HTTP status, or 0 when the server never answered.</summary>
        public long StatusCode { get; }

        /// <summary>The server's <c>error_code</c>, or null.</summary>
        public string ErrorCode { get; }

        /// <summary>The raw error from the server or the transport. Never shown to the user.</summary>
        public string Detail { get; }

        /// <summary>
        /// Everything known about a failure, on one line, for the log: for an ApiException
        /// the status, error code and the server's own text as well.
        /// </summary>
        public static string Describe(Exception error)
        {
            if (!(error is ApiException api))
            {
                return error?.Message;
            }

            string code = api.ErrorCode != null ? ", " + api.ErrorCode : "";
            return $"{api.Message} [HTTP {api.StatusCode}{code}] {api.Detail}".TrimEnd();
        }

        public ApiException(string message, long statusCode = 0, Exception innerException = null, string errorCode = null, string detail = null)
            : base(message, innerException)
        {
            StatusCode = statusCode;
            ErrorCode = errorCode;
            Detail = detail;
        }

        /// <summary>
        /// The error for a failed request: a message chosen from the server's error_code,
        /// or from the status when there is none, never the server's own text.
        /// </summary>
        /// <param name="transportError">UnityWebRequest.error.</param>
        /// <param name="body">The answer's body, or null.</param>
        public static ApiException FromResponse(long statusCode, string transportError, string body)
        {
            string errorCode = null;
            JObject context = null;
            if (!string.IsNullOrEmpty(body))
            {
                try
                {
                    JObject json = JObject.Parse(body);
                    errorCode = json["error_code"]?.Type == JTokenType.String ? (string)json["error_code"] : null;
                    context = json["context"] as JObject;
                }
                catch (JsonException)
                {
                    // Not our JSON error shape (plain text, a FastAPI validation list, a clamped body).
                }
            }

            string detail = string.IsNullOrEmpty(body) ? transportError : $"{transportError} - {body}";
            string message = MessageForCode(errorCode, context) ?? MessageForStatus(statusCode, transportError);
            return new ApiException(message, statusCode, null, errorCode, detail);
        }

        // One entry per error_code AstroAPI raises (api/exceptions.py, api/error_handlers.py).
        private static string MessageForCode(string errorCode, JObject context)
        {
            switch (errorCode)
            {
                case "PROJECT_NOT_FOUND":
                    return "The project no longer exists on the server.";
                case "FILE_NOT_FOUND":
                    return "The file is no longer part of this project.";
                case "RENDER_NOT_FOUND":
                    return "The file has no render settings yet: process it first.";
                case "MISSING_AXES":
                    return "Select a variable for each axis before processing"
                        + ListFrom(context, "missing_axes", " (missing: {0})", upper: true) + ".";
                case "INVALID_FILE_EXTENSION":
                    return "Unsupported file type" + ListFrom(context, "allowed_extensions", ". Allowed: {0}") + ".";
                case "MIXED_FILE_TYPES":
                    return "A project cannot mix different file types.";
                case "FILE_PROCESSING_ERROR":
                case "DATA_PROCESSING_ERROR":
                    return "The server could not process the data. Check that the file is valid.";
                default:
                    return null;
            }
        }

        private static string MessageForStatus(long statusCode, string transportError)
        {
            if (statusCode == 0)
            {
                return transportError != null && transportError.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "The server took too long to answer."
                    : "Cannot reach the Astrovisio server. Check that it is running.";
            }

            if (statusCode == 404)
            {
                return "The requested item no longer exists on the server.";
            }

            if (statusCode == 400 || statusCode == 422)
            {
                return "The server rejected the request.";
            }

            return statusCode >= 500
                ? "The server ran into an internal error."
                : $"The server answered with an error (HTTP {statusCode}).";
        }

        private static string ListFrom(JObject context, string key, string format, bool upper = false)
        {
            if (!(context?[key] is JArray items) || items.Count == 0)
            {
                return string.Empty;
            }

            string list = string.Join(", ", items.Select(item => upper ? item.ToString().ToUpperInvariant() : item.ToString()));
            return string.Format(format, list);
        }
    }
}
