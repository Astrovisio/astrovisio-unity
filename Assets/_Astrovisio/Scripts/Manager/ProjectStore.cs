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
using System.Threading;
using System.Threading.Tasks;

namespace Astrovisio
{
    /// <summary>
    /// The local copy of the projects: one live instance per project and file, kept in step
    /// with the server without losing edits that have not been saved yet.
    /// </summary>
    /// <remarks>
    /// <para><b>Identity map.</b> Server data is merged into the cached instances, never swapped
    /// in, so a reference a view holds stays live.</para>
    /// <para><b>Unit of work.</b> Edits are registered with <see cref="QueueSave"/> or
    /// <see cref="SaveAsync"/>. A registered file is left alone by merges until the server has
    /// confirmed it, and is what <see cref="SaveAllAsync"/> sends. Changes nobody registered are
    /// never sent: a file update makes the server drop the file's processed result and render
    /// settings, so it must only happen on purpose.</para>
    /// <para><b>One save per file at a time.</b> A save waits for the one in flight, then sends
    /// the file as it is by then, and the answer to a request never overwrites edits made after
    /// it went out.</para>
    /// <para>Main thread only, like the rest of the app.</para>
    /// </remarks>
    public sealed class ProjectStore
    {
        private readonly List<Project> projects = new List<Project>();
        private readonly Dictionary<(int projectId, int fileId), FileEntry> entries = new Dictionary<(int projectId, int fileId), FileEntry>();
        private readonly Func<int, File, Task<File>> sendFile;
        private readonly TimeSpan saveDelay;
        private readonly Func<TimeSpan, CancellationToken, Task> delay;
        private long confirmedSaves;

        /// <summary>Raised after the server confirmed a save of the file.</summary>
        public event Action<int, File> FileSaved;

        /// <summary>Raised when a queued save fails. <see cref="SaveAsync"/> throws instead.</summary>
        public event Action<int, File, Exception> QueuedSaveFailed;

        /// <param name="sendFile">Sends the file as it is now and returns the server's copy.</param>
        /// <param name="saveDelay">How long a queued save waits for further edits.</param>
        /// <param name="delay">The clock, replaceable for tests. Defaults to Task.Delay.</param>
        public ProjectStore(Func<int, File, Task<File>> sendFile, TimeSpan saveDelay, Func<TimeSpan, CancellationToken, Task> delay = null)
        {
            this.sendFile = sendFile ?? throw new ArgumentNullException(nameof(sendFile));
            this.saveDelay = saveDelay;
            this.delay = delay ?? ((duration, token) => Task.Delay(duration, token));
        }

        // ===== Identity map =====

        public IReadOnlyList<Project> Projects => projects;

        public Project Get(int projectId)
        {
            return projects.Find(p => p.Id == projectId);
        }

        public File GetFile(int projectId, int fileId)
        {
            return Get(projectId)?.GetFile(fileId);
        }

        /// <summary>
        /// Merges a project the server returned into the cached instance, or caches it.
        /// Files with unsaved changes keep their local state.
        /// </summary>
        /// <param name="readMark">
        /// <see cref="ReadMark"/> taken before the request that returned
        /// <paramref name="fromServer"/>. Files whose save was confirmed after it keep their
        /// local state too: the answer may predate that save.
        /// </param>
        /// <returns>The cached instance.</returns>
        public Project Merge(Project fromServer, long? readMark = null)
        {
            if (fromServer == null)
            {
                return null;
            }

            Project cached = Get(fromServer.Id);
            if (cached == null)
            {
                projects.Add(fromServer);
                foreach (File file in FilesOf(fromServer))
                {
                    MarkSynced(fromServer.Id, file);
                }
                return fromServer;
            }

            HashSet<int> unsaved = new HashSet<int>(FilesOf(cached)
                .Where(f => HasUnsavedChanges(cached.Id, f) || SavedSince(cached.Id, f, readMark))
                .Select(f => f.Id));
            cached.UpdateFrom(fromServer, file => unsaved.Contains(file.Id));

            foreach (File file in FilesOf(cached))
            {
                if (!unsaved.Contains(file.Id))
                {
                    MarkSynced(cached.Id, file);
                }
            }

            ForgetMissingFiles(cached);
            return cached;
        }

        /// <summary>Merges the server's whole list; projects it no longer has are removed.</summary>
        public void MergeAll(IEnumerable<Project> fromServer)
        {
            HashSet<int> kept = new HashSet<int>();
            foreach (Project project in fromServer)
            {
                if (project == null)
                {
                    continue;
                }

                Merge(project);
                kept.Add(project.Id);
            }

            foreach (Project gone in projects.Where(p => !kept.Contains(p.Id)).ToList())
            {
                Remove(gone.Id);
            }
        }

        /// <summary>
        /// Merges only name, description, favourite flag and dates. Meant for the answer to a
        /// project update, whose file data may predate a file save that finished meanwhile.
        /// </summary>
        public Project MergeMetadata(Project fromServer)
        {
            if (fromServer == null)
            {
                return null;
            }

            Project cached = Get(fromServer.Id);
            if (cached == null)
            {
                return Merge(fromServer);
            }

            cached.UpdateMetadataFrom(fromServer);
            return cached;
        }

        /// <summary>Merges one file the server returned, unless it has unsaved changes.</summary>
        /// <returns>The cached instance, or null when the store does not have the file.</returns>
        public File MergeFile(int projectId, File fromServer)
        {
            if (fromServer == null)
            {
                return null;
            }

            File cached = GetFile(projectId, fromServer.Id);
            if (cached == null || HasUnsavedChanges(projectId, cached))
            {
                return cached;
            }

            cached.UpdateFrom(fromServer);
            MarkSynced(projectId, cached);
            return cached;
        }

        /// <summary>Forgets a project and drops its queued saves.</summary>
        public void Remove(int projectId)
        {
            projects.RemoveAll(p => p.Id == projectId);

            foreach ((int, int) key in entries.Keys.Where(k => k.projectId == projectId).ToList())
            {
                entries[key].CancelPendingSave();
                entries.Remove(key);
            }
        }

        // ===== Unit of work =====

        /// <summary>
        /// Counts confirmed saves. Take it before a read and pass it to <see cref="Merge"/>, so
        /// an answer older than a save cannot undo it.
        /// </summary>
        public long ReadMark => confirmedSaves;

        /// <summary>
        /// Drops the edits whose save failed, so the next merge brings back the server's state.
        /// Without it a save the server keeps refusing would pin the file forever.
        /// </summary>
        /// <returns>True when something was dropped.</returns>
        public bool DiscardFailedEdits(int projectId)
        {
            bool discarded = false;
            foreach (FileEntry entry in entries.Values.Where(e => e.ProjectId == projectId && e.SaveFailed && !e.Saving))
            {
                entry.CancelPendingSave();
                entry.Dirty = false;
                entry.SaveFailed = false;
                discarded = true;
            }
            return discarded;
        }

        private bool SavedSince(int projectId, File file, long? readMark)
        {
            return readMark.HasValue
                && entries.TryGetValue((projectId, file.Id), out FileEntry entry)
                && entry.ConfirmedAt > readMark.Value;
        }

        /// <summary>True from the moment an edit is registered until the server has confirmed it.</summary>
        public bool HasUnsavedChanges(int projectId, File file)
        {
            return file != null
                && entries.TryGetValue((projectId, file.Id), out FileEntry entry)
                && (entry.Dirty || entry.Saving || entry.PendingSave != null);
        }

        /// <summary>
        /// Registers the file's edits and saves them after the save delay. Edits arriving
        /// meanwhile restart the wait, so a burst of edits becomes one request.
        /// </summary>
        /// <returns>False when the file has nothing to save.</returns>
        public bool QueueSave(int projectId, File file)
        {
            FileEntry entry = Track(projectId, file);
            if (!Register(entry))
            {
                return false;
            }

            SchedulePendingSave(entry);
            return true;
        }

        /// <summary>
        /// Registers the file's edits and saves them now, after any save already in flight.
        /// Throws when the server refuses them: they stay registered and go out with the next save.
        /// </summary>
        /// <returns>True when a request was sent, false when there was nothing to save.</returns>
        public Task<bool> SaveAsync(int projectId, File file)
        {
            FileEntry entry = Track(projectId, file);
            Register(entry);
            return SaveRegisteredAsync(entry);
        }

        /// <summary>
        /// Saves every file of the project with registered edits, and waits for the saves in flight.
        /// </summary>
        public Task SaveAllAsync(int projectId)
        {
            List<FileEntry> due = entries.Values
                .Where(e => e.ProjectId == projectId && (e.Dirty || e.Saving || e.PendingSave != null))
                .ToList();

            return Task.WhenAll(due.Select(SaveRegisteredAsync).ToList());
        }

        /// <summary>
        /// Saves the file's registered edits, then runs <paramref name="operation"/> while no
        /// other save of the file can start. For work that needs the server to have the latest
        /// edits and keep them while it runs, like processing.
        /// </summary>
        public async Task RunExclusiveAsync(int projectId, File file, Func<Task> operation)
        {
            FileEntry entry = Track(projectId, file);
            entry.CancelPendingSave();
            await RunGatedAsync(entry, async () =>
            {
                await SaveLockedAsync(entry);
                await operation();
                return true;
            });
        }

        private Task<bool> SaveRegisteredAsync(FileEntry entry)
        {
            entry.CancelPendingSave();
            return RunGatedAsync(entry, () => SaveLockedAsync(entry));
        }

        /// <summary>
        /// Runs <paramref name="work"/> after every earlier gated call of the file has ended.
        /// </summary>
        /// <remarks>
        /// A chain of tasks rather than a SemaphoreSlim: the semaphore wakes its waiters from
        /// the thread pool, this resumes them on the calling thread.
        /// </remarks>
        private static async Task<T> RunGatedAsync<T>(FileEntry entry, Func<Task<T>> work)
        {
            Task previous = entry.Tail;
            TaskCompletionSource<bool> done = new TaskCompletionSource<bool>();
            entry.Tail = done.Task;
            try
            {
                await previous;
                return await work();
            }
            finally
            {
                done.SetResult(true);
            }
        }

        private async Task<bool> SaveLockedAsync(FileEntry entry)
        {
            if (!entry.Dirty)
            {
                return false;
            }

            string sent = entry.File.GetEditFingerprint();
            if (sent == entry.SyncedFingerprint)
            {
                // Edited back to what the server already has.
                entry.Dirty = false;
                return false;
            }

            File fromServer;
            entry.Saving = true;
            try
            {
                fromServer = await sendFile(entry.ProjectId, entry.File);
                entry.SaveFailed = false;
            }
            catch
            {
                entry.SaveFailed = true;
                throw;
            }
            finally
            {
                entry.Saving = false;
            }

            entry.ConfirmedAt = ++confirmedSaves;

            if (entry.File.GetEditFingerprint() == sent)
            {
                entry.File.UpdateFrom(fromServer);
                entry.SyncedFingerprint = entry.File.GetEditFingerprint();
                entry.Dirty = false;
                entry.CancelPendingSave();
            }
            else
            {
                // Edited while the request was out: for those fields the answer is already
                // stale, so they stay as they are and go out with the next save.
                entry.SyncedFingerprint = sent;
                if (entry.PendingSave == null)
                {
                    SchedulePendingSave(entry);
                }
            }

            FileSaved?.Invoke(entry.ProjectId, entry.File);
            return true;
        }

        private void SchedulePendingSave(FileEntry entry)
        {
            entry.CancelPendingSave();
            entry.PendingSave = new CancellationTokenSource();
            _ = SaveAfterDelayAsync(entry, entry.PendingSave.Token);
        }

        private async Task SaveAfterDelayAsync(FileEntry entry, CancellationToken token)
        {
            try
            {
                await delay(saveDelay, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            // Cancelled after the delay ended but before this ran: a newer save took over.
            if (token.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await SaveRegisteredAsync(entry);
            }
            catch (Exception ex)
            {
                // A project removed meanwhile has nobody left to tell.
                if (Get(entry.ProjectId) != null)
                {
                    QueuedSaveFailed?.Invoke(entry.ProjectId, entry.File, ex);
                }
            }
        }

        /// <returns>False when the file has nothing to save.</returns>
        private static bool Register(FileEntry entry)
        {
            if (!entry.Dirty && entry.File.GetEditFingerprint() == entry.SyncedFingerprint)
            {
                return false;
            }

            entry.Dirty = true;
            return true;
        }

        private FileEntry Track(int projectId, File file)
        {
            if (file == null)
            {
                throw new ArgumentNullException(nameof(file));
            }

            if (!entries.TryGetValue((projectId, file.Id), out FileEntry entry))
            {
                // Never merged: what the server has is unknown, so a registered edit is always sent.
                entry = new FileEntry(projectId, file);
                entries.Add((projectId, file.Id), entry);
            }

            entry.File = file;
            return entry;
        }

        private void MarkSynced(int projectId, File file)
        {
            Track(projectId, file).SyncedFingerprint = file.GetEditFingerprint();
        }

        /// <summary>Drops the entries of files the project no longer has, with their queued saves.</summary>
        private void ForgetMissingFiles(Project project)
        {
            HashSet<int> present = new HashSet<int>(FilesOf(project).Select(f => f.Id));

            foreach ((int, int) key in entries.Keys.Where(k => k.projectId == project.Id && !present.Contains(k.fileId)).ToList())
            {
                entries[key].CancelPendingSave();
                entries.Remove(key);
            }
        }

        private static IEnumerable<File> FilesOf(Project project)
        {
            return project.Files?.Where(f => f != null) ?? Enumerable.Empty<File>();
        }

        private sealed class FileEntry
        {
            public readonly int ProjectId;
            /// <summary>Ends when the last gated call of the file ends.</summary>
            public Task Tail = Task.CompletedTask;
            public File File;

            /// <summary>The edit fingerprint the server last confirmed; null when unknown.</summary>
            public string SyncedFingerprint;

            /// <summary>An edit was registered and the server has not confirmed it yet.</summary>
            public bool Dirty;

            /// <summary>A request is out.</summary>
            public bool Saving;

            /// <summary>The last save was refused or never answered.</summary>
            public bool SaveFailed;

            /// <summary>Value of the confirmed-saves counter when this file's last save was confirmed.</summary>
            public long ConfirmedAt;

            /// <summary>A queued save waiting for its delay.</summary>
            public CancellationTokenSource PendingSave;

            public FileEntry(int projectId, File file)
            {
                ProjectId = projectId;
                File = file;
            }

            public void CancelPendingSave()
            {
                if (PendingSave == null)
                {
                    return;
                }

                PendingSave.Cancel();
                PendingSave.Dispose();
                PendingSave = null;
            }
        }
    }
}
