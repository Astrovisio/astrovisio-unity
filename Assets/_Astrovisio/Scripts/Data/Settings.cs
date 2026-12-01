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
using CatalogData;
using Newtonsoft.Json;
using UnityEngine;

namespace Astrovisio
{
    public class Settings
    {

        private List<Setting> variables;
        private string path;
        private float noise;

        [JsonProperty("variables")]
        public List<Setting> Variables
        {
            get => variables;
            set => variables = value;
        }

        [JsonProperty("path")]
        public string Path
        {
            get => path;
            set => path = value;
        }

        [JsonProperty("noise")]
        public float Noise
        {
            get =>  noise;
            set => noise = value;
        }

        /// <summary>
        /// Copies another instance's values in while keeping this instance and its
        /// <see cref="Setting"/> objects, which views hold on to. Settings are matched by name.
        /// </summary>
        public void UpdateFrom(Settings other)
        {
            if (other == null || ReferenceEquals(other, this))
            {
                return;
            }

            Path = other.Path;
            Noise = other.Noise;

            // Same list, e.g. a save answered with the values it was sent: nothing to merge.
            if (ReferenceEquals(other.Variables, variables))
            {
                return;
            }

            if (other.Variables == null)
            {
                variables?.Clear();
                return;
            }

            variables ??= new List<Setting>();
            variables.RemoveAll(local => local == null || !other.Variables.Exists(o => o != null && o.Name == local.Name));

            foreach (Setting incoming in other.Variables)
            {
                if (incoming == null)
                {
                    continue;
                }

                Setting existing = variables.Find(s => s.Name == incoming.Name);
                if (existing != null)
                {
                    existing.UpdateFrom(incoming);
                }
                else
                {
                    variables.Add(incoming.Clone());
                }
            }
        }

        public void SetDefaults(File file)
        {
            Noise = 0f;

            if (variables == null)
            {
                variables = new List<Setting>();
            }
            else
            {
                variables.Clear();
            }

            foreach (Variable variable in file.Variables)
            {
                if (!variable.Selected)
                {
                    continue;
                }

                Setting setting = new Setting
                {
                    Name = variable.Name,
                    Mapping = null,
                    ThrMin = variable.ThrMin,
                    ThrMax = variable.ThrMax,
                    ThrMinSel = variable.ThrMin,
                    ThrMaxSel = variable.ThrMax,
                    Scaling = ScalingType.Linear.ToString(),
                    Colormap = ColorMapEnum.Autumn.ToString(),
                    Opacity = null,
                    InvertMapping = false,
                };

                // Debug.Log(setting.ToString());

                variables.Add(setting);
            }
        }

        public override string ToString()
        {
            string response = "";
            foreach (Setting setting in variables)
            {
                response += "\n\n" + setting.ToString();
            }
            return response;
        }

    }

}
