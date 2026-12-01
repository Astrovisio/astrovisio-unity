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
using Newtonsoft.Json;

namespace Astrovisio
{
    public class UpdateFileRequest
    {
        [JsonProperty("type")]
        public string Type { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("path")]
        public string Path { get; set; }

        [JsonProperty("size")]
        public long Size { get; set; }

        [JsonProperty("processed")]
        public bool Processed { get; set; }

        [JsonProperty("downsampling")]
        public float Downsampling { get; set; }

        [JsonProperty("order")]
        public int Order { get; set; }

        [JsonProperty("processed_path")]
        public string ProcessedPath { get; set; }

        [JsonProperty("variables")]
        public List<Variable> Variables { get; set; }

        /// <summary>
        /// The request that saves <paramref name="file"/> as it is now.
        /// </summary>
        /// <remarks>
        /// The variables list is shared, not copied: serialize the request right away, before
        /// anything else can edit the file.
        /// </remarks>
        public static UpdateFileRequest From(File file)
        {
            return new UpdateFileRequest
            {
                Type = file.Type,
                Name = file.Name,
                Path = file.Path,
                Size = file.Size,
                Processed = file.Processed,
                Downsampling = file.Downsampling,
                Order = file.Order,
                ProcessedPath = file.ProcessedPath,
                Variables = file.Variables
            };
        }

    }

}
