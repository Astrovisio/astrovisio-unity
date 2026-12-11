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

using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Astrovisio
{
    public static class DebugUtility
    {
        /// <summary>
        /// Writes a processed dataset as CSV, header first, for inspection outside the app.
        /// </summary>
        public static void SaveDataPackCsv(DataPack dataPack, string filePath)
        {
            if (dataPack == null)
            {
                Debug.LogError("[DebugUtility] SaveDataPackCsv: no dataset to save.");
                return;
            }

            var culture = System.Globalization.CultureInfo.InvariantCulture;

            // Written row by row rather than accumulated in a StringBuilder: a full
            // dataset would otherwise become a multi-gigabyte string in memory.
            using (var writer = new StreamWriter(filePath, false, Encoding.UTF8))
            {
                if (dataPack.Columns != null && dataPack.Columns.Length > 0)
                {
                    writer.WriteLine(string.Join(",", dataPack.Columns));
                }

                if (dataPack.ColumnValues != null)
                {
                    int columnCount = dataPack.ColumnCount;
                    for (int row = 0; row < dataPack.RowCount; row++)
                    {
                        for (int col = 0; col < columnCount; col++)
                        {
                            if (col > 0)
                            {
                                writer.Write(',');
                            }
                            writer.Write(dataPack.ColumnValues[col][row].ToString(culture));
                        }
                        writer.WriteLine();
                    }
                }
            }

            Debug.Log("CSV saved in: " + filePath);
        }

        /// <summary>
        /// Pretty-print JSON if valid; otherwise returns the original text.
        /// Handles both objects and arrays.
        /// </summary>
        public static string TryPrettifyJson(string text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
            try
            {
                var token = JToken.Parse(text);
                return token.ToString(Formatting.Indented);
            }
            catch
            {
                return text;
            }
        }

    }

}
