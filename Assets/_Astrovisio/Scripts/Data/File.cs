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
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;


namespace Astrovisio
{
    public class File
    {
        private string type;
        private string path;
        private bool processed;
        private long? totalPoints;
        private long? processedPoints;
        private float downsampling = 1f;
        private string processedPath;
        private int order;
        private string name;
        private long size;
        private int id;
        private List<Variable> variables = new();


        [JsonProperty("type")]
        public string Type
        {
            get => type;
            set
            {
                if (type != value)
                {
                    type = value;
                }
            }
        }

        [JsonProperty("path")]
        public string Path
        {
            get => path;
            set
            {
                if (path != value)
                {
                    path = value;
                }
            }
        }
        

        [JsonProperty("processed")]
        public bool Processed
        {
            get => processed;
            set
            {
                if (processed != value)
                {
                    processed = value;
                }
            }
        }

        public long ProcessedPoints
        {
            get
            {
                if (processedPoints.HasValue)
                {
                    return processedPoints.Value;
                }
                return 0;
            }
            set
            {
                if (processedPoints != value)
                {
                    processedPoints = value;
                }
            }
        }

        [JsonProperty("total_points")]
        public long TotalPoints
        {
            get
            {
                if (totalPoints.HasValue)
                {
                    return totalPoints.Value;
                }
                return 0;
            }
            set
            {
                if (totalPoints != value)
                {
                    totalPoints = value;
                }
            }
        }

        [JsonProperty("downsampling")]
        public float Downsampling
        {
            get => downsampling;
            set
            {
                if (downsampling != value)
                {
                    downsampling = value;
                }
            }
        }

        [JsonProperty("processed_path")]
        public string ProcessedPath
        {
            get => processedPath;
            set
            {
                if (processedPath != value)
                {
                    processedPath = value;
                }
            }
        }

        [JsonProperty("order")]
        public int Order
        {
            get => order;
            set
            {
                if (order != value)
                {
                    order = value;
                }
            }
        }

        [JsonProperty("id")]
        public int Id
        {
            get => id;
            set
            {
                if (id != value)
                {
                    id = value;
                }
            }
        }

        [JsonProperty("name")]
        public string Name
        {
            get => name;
            set
            {
                if (name != value)
                {
                    name = value;
                }
            }
        }

        [JsonProperty("size")]
        public long Size
        {
            get => size;
            set
            {
                if (size != value)
                {
                    size = value;
                }
            }
        }

        [JsonProperty("variables")]
        public List<Variable> Variables
        {
            get => variables;
            set
            {
                if (variables != value)
                {
                    variables = value ?? new List<Variable>();
                }
            }
        }

        /// <summary>
        /// Variables the server left out because they have no finite value. Only the answer
        /// that added the file fills it; it is not stored on the server.
        /// </summary>
        [JsonProperty("skipped_variables")]
        public List<string> SkippedVariables { get; set; } = new();

        public Variable GetVariable(string varName)
        {
            return Variables.FirstOrDefault(v => v.Name == varName);
        }

        public Variable GetAxisVariable(Axis axis)
        {
            switch (axis)
            {
                case Axis.X:
                    return Variables.FirstOrDefault(v => v.XAxis == true);
                case Axis.Y:
                    return Variables.FirstOrDefault(v => v.YAxis == true);
                case Axis.Z:
                    return Variables.FirstOrDefault(v => v.ZAxis == true);
                default:
                    return null;
            }
        }

        public void UpdateFrom(File other)
        {
            if (other == null)
            {
                return;
            }

            Type = other.Type;
            Path = other.Path;
            Processed = other.Processed;
            Downsampling = other.Downsampling;
            ProcessedPath = other.ProcessedPath;
            Order = other.Order;
            Name = other.Name;
            Size = other.Size;
            totalPoints = other.totalPoints;
            Id = other.Id;


            if (other.Variables == null)
            {
                if (Variables != null && Variables.Count > 0)
                {
                    Variables.Clear();
                }
                return;
            }

            if (Variables == null)
            {
                Variables = new List<Variable>();
            }

            // --- Removal pass ---
            // Iterate backwards so we can safely remove items by index.
            // For each local variable, check if it still exists in 'other' by Name; if not, remove it.
            for (int i = Variables.Count - 1; i >= 0; i--)
            {
                Variable currentVar = Variables[i];

                if (currentVar == null)
                {
                    Variables.RemoveAt(i);
                    continue;
                }

                bool existsInOther = false;

                foreach (Variable ov in other.Variables)
                {

                    if (ov != null && ov.Name == currentVar.Name)
                    {
                        existsInOther = true;
                        break;
                    }
                }

                if (!existsInOther)
                {
                    Variables.RemoveAt(i);
                }
            }


            foreach (Variable otherVar in other.Variables)
            {
                if (otherVar == null)
                {
                    continue;
                }

                bool found = false;

                for (int i = 0; i < Variables.Count; i++)
                {
                    Variable current = Variables[i];
                    if (current != null && current.Name == otherVar.Name)
                    {
                        // Keep the same reference and just update its fields.
                        current.UpdateFrom(otherVar);
                        found = true;
                        break;
                    }
                }

                // If not found, this is a new variable -> instantiate and copy data.
                if (!found)
                {
                    Variable newVar = new Variable();
                    newVar.UpdateFrom(otherVar);
                    Variables.Add(newVar);
                }
            }
        }

        /// <summary>
        /// Every field a save sends that the user can change, as one string. Two equal
        /// fingerprints mean a save would not change anything on the server.
        /// </summary>
        /// <remarks>
        /// The processed state is left out on purpose: it is the server's to decide, and
        /// the app flips it locally without that being an edit.
        /// </remarks>
        internal string GetEditFingerprint()
        {
            StringBuilder builder = new StringBuilder();
            builder.Append(Downsampling.ToString("R", CultureInfo.InvariantCulture)).Append(';').Append(Order);

            foreach (Variable variable in Variables)
            {
                builder.Append(';');
                variable?.AppendEditFingerprint(builder);
            }

            return builder.ToString();
        }

        /// <summary>
        /// Copies the user's choices - downsampling, order, and each variable's selection,
        /// axis and thresholds - from another copy of the same file, such as one read back
        /// from a saved project. Variables are matched by name.
        /// </summary>
        internal void CopyEditsFrom(File other)
        {
            if (other == null)
            {
                return;
            }

            Downsampling = other.Downsampling;
            Order = other.Order;

            if (other.Variables == null)
            {
                return;
            }

            foreach (Variable variable in Variables)
            {
                Variable saved = other.Variables.FirstOrDefault(v => v != null && v.Name == variable.Name);
                if (saved == null)
                {
                    continue;
                }

                variable.Selected = saved.Selected;
                variable.XAxis = saved.XAxis;
                variable.YAxis = saved.YAxis;
                variable.ZAxis = saved.ZAxis;
                variable.ThrMinSel = saved.ThrMinSel;
                variable.ThrMaxSel = saved.ThrMaxSel;
            }
        }

        public File DeepCopy()
        {
            string json = JsonConvert.SerializeObject(this);
            return JsonConvert.DeserializeObject<File>(json);
        }

    }

}
