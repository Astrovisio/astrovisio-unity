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
using System.Linq;

namespace Astrovisio
{
    /// <summary>
    /// What the app holds in memory for one open project: the processed datasets, the reel
    /// that steps through them, and the render settings of each file.
    /// </summary>
    /// <remarks>
    /// Created when the project is opened and disposed when it is closed or deleted, so none
    /// of it outlives the project. That is what frees the datasets, hundreds of megabytes each.
    /// </remarks>
    public sealed class ProjectSession : IDisposable
    {
        private readonly ProjectReel reel = new ProjectReel();
        private readonly Dictionary<int, Settings> settingsByFile = new Dictionary<int, Settings>();
        private int cursor;

        public ProjectSession(Project project)
        {
            Project = project ?? throw new ArgumentNullException(nameof(project));
        }

        /// <summary>The cached project instance.</summary>
        public Project Project { get; }

        // ===== Processed datasets and reel =====

        public int ReelCount => reel.Count;

        /// <summary>The file the reel points at, or null when no dataset is loaded.</summary>
        public int? CurrentFileId => reel.Count == 0 ? (int?)null : reel.GetAt(cursor).FileId;

        public DataContainer CurrentData => reel.Count == 0 ? null : reel.GetAt(cursor).Data;

        public File CurrentFile => CurrentData?.File;

        public bool TryGetData(int fileId, out DataContainer data)
        {
            return reel.TryGet(fileId, out data);
        }

        public void SetData(int fileId, DataContainer data)
        {
            reel.AddOrUpdate(fileId, data);
            SyncReel();
        }

        public void RemoveData(int fileId)
        {
            int? current = CurrentFileId;
            if (reel.Remove(fileId))
            {
                RestoreCursor(current);
            }
        }

        /// <summary>
        /// Orders the reel like the project's files and drops the datasets of files that are
        /// no longer processed, or no longer in the project.
        /// </summary>
        public void SyncReel()
        {
            int? current = CurrentFileId;
            int[] ordered = (Project.Files ?? new List<File>())
                .Where(f => f != null && f.Processed && reel.TryGet(f.Id, out _))
                .OrderBy(f => f.Order)
                .Select(f => f.Id)
                .ToArray();

            reel.SetOrder(ordered);

            HashSet<int> kept = new HashSet<int>(ordered);
            foreach (int fileId in reel.OrderedIds)
            {
                if (!kept.Contains(fileId))
                {
                    reel.Remove(fileId);
                }
            }

            RestoreCursor(current);
        }

        /// <summary>Moves to the next dataset, wrapping around.</summary>
        /// <returns>Its file id, or -1 when the reel is empty.</returns>
        public int MoveNext()
        {
            return Step(1);
        }

        /// <summary>Moves to the previous dataset, wrapping around.</summary>
        /// <returns>Its file id, or -1 when the reel is empty.</returns>
        public int MovePrev()
        {
            return Step(-1);
        }

        private int Step(int delta)
        {
            int count = reel.Count;
            if (count == 0)
            {
                return -1;
            }

            cursor = ((cursor + delta) % count + count) % count;
            return reel.GetAt(cursor).FileId;
        }

        /// <summary>
        /// Points the cursor back at the file the user was looking at, which other files
        /// coming, going or moving would otherwise shift it off. When that file is gone, the
        /// dataset now in its place becomes the current one.
        /// </summary>
        private void RestoreCursor(int? fileId)
        {
            int index = fileId.HasValue ? reel.IndexOf(fileId.Value) : -1;
            cursor = index >= 0 ? index : reel.Count == 0 ? 0 : Math.Clamp(cursor, 0, reel.Count - 1);
        }

        // ===== Render settings =====

        public bool TryGetSettings(int fileId, out Settings settings)
        {
            return settingsByFile.TryGetValue(fileId, out settings);
        }

        /// <summary>
        /// Stores a file's render settings. Values are merged into the instance already held,
        /// so views keeping a reference to it, or to its settings, stay live.
        /// </summary>
        /// <returns>The instance held for the file.</returns>
        public Settings SetSettings(int fileId, Settings settings)
        {
            if (settingsByFile.TryGetValue(fileId, out Settings cached))
            {
                cached.UpdateFrom(settings);
                return cached;
            }

            settingsByFile[fileId] = settings;
            return settings;
        }

        public void Dispose()
        {
            reel.Clear();
            settingsByFile.Clear();
            cursor = 0;
        }
    }
}
