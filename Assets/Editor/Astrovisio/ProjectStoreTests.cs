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
using NUnit.Framework;

namespace Astrovisio.Tests
{
    /// <summary>
    /// <see cref="ProjectStore"/>: merges never clobber edits waiting to be saved, saves of a
    /// file never overlap, and an answer never undoes edits made after its request.
    /// </summary>
    /// <remarks>
    /// Everything runs on the test thread: continuations go through <see cref="MainThreadLoop"/>
    /// (one thread, like Unity's), the server answers when the test says so, and the save delay
    /// ends when the test says so.
    /// </remarks>
    public class ProjectStoreTests
    {
        private MainThreadLoop loop;
        private FakeServer server;
        private ManualClock clock;
        private ProjectStore store;

        [SetUp]
        public void SetUp()
        {
            loop = new MainThreadLoop();
            server = new FakeServer();
            clock = new ManualClock();
            store = new ProjectStore(server.Send, TimeSpan.FromMilliseconds(100), clock.Delay);
        }

        [TearDown]
        public void TearDown()
        {
            loop.Dispose();
        }

        [Test]
        public void Merge_KeepsTheInstanceAlreadyCached()
        {
            Project cached = store.Merge(MakeProject(1, MakeFile(10)));
            File cachedFile = cached.Files[0];

            Project fromServer = MakeProject(1, MakeFile(10));
            fromServer.Name = "Renamed";
            fromServer.Files[0].Variables[0].ThrMinSel = 2;
            Project merged = store.Merge(fromServer);

            Assert.AreSame(cached, merged);
            Assert.AreSame(cachedFile, merged.Files[0]);
            Assert.AreEqual("Renamed", merged.Name);
            Assert.AreEqual(2, cachedFile.Variables[0].ThrMinSel);
        }

        [Test]
        public void Merge_LeavesAFileWithQueuedEditsAlone()
        {
            File file = store.Merge(MakeProject(1, MakeFile(10))).Files[0];
            file.Variables[0].ThrMinSel = 3;
            store.QueueSave(1, file);

            Project fromServer = MakeProject(1, MakeFile(10));
            fromServer.Files[0].Variables[0].ThrMinSel = 7;
            store.Merge(fromServer);

            Assert.AreEqual(3, file.Variables[0].ThrMinSel);
            Assert.IsTrue(store.HasUnsavedChanges(1, file));
        }

        [Test]
        public void QueueSave_WithNothingChanged_SendsNothing()
        {
            File file = store.Merge(MakeProject(1, MakeFile(10))).Files[0];

            Assert.IsFalse(store.QueueSave(1, file));
            clock.Elapse();
            loop.RunPending();

            Assert.AreEqual(0, server.Requests.Count);
            Assert.IsFalse(store.HasUnsavedChanges(1, file));
        }

        [Test]
        public void QueueSave_TurnsABurstOfEditsIntoOneRequestWithTheLatestState()
        {
            File file = store.Merge(MakeProject(1, MakeFile(10))).Files[0];

            for (int i = 1; i <= 5; i++)
            {
                file.Variables[0].ThrMinSel = i;
                Assert.IsTrue(store.QueueSave(1, file));
            }
            clock.Elapse();
            loop.RunPending();

            Assert.AreEqual(1, server.Requests.Count);
            Assert.AreEqual(5, server.Requests[0].Sent.Variables[0].ThrMinSel);
        }

        [Test]
        public void SaveAsync_WaitsForTheRequestInFlightBeforeSendingTheNextOne()
        {
            File file = store.Merge(MakeProject(1, MakeFile(10))).Files[0];

            file.Variables[0].ThrMinSel = 1;
            Task first = store.SaveAsync(1, file);
            file.Variables[0].ThrMinSel = 2;
            Task second = store.SaveAsync(1, file);
            loop.RunPending();

            Assert.AreEqual(1, server.Requests.Count, "the second save must wait for the first answer");

            server.AnswerAll();
            loop.RunPending();
            server.AnswerAll();
            loop.RunPending();

            Assert.AreEqual(2, server.Requests.Count);
            Assert.AreEqual(2, server.Requests[1].Sent.Variables[0].ThrMinSel);
            Assert.IsTrue(first.IsCompleted && second.IsCompleted);
            Assert.IsFalse(store.HasUnsavedChanges(1, file));
        }

        [Test]
        public void AnAnswerToAnOlderRequest_DoesNotUndoNewerEdits()
        {
            File file = store.Merge(MakeProject(1, MakeFile(10))).Files[0];

            file.Variables[0].ThrMinSel = 1;
            store.QueueSave(1, file);
            clock.Elapse();
            loop.RunPending();

            // Edited while that request is out.
            file.Variables[0].ThrMinSel = 2;
            store.QueueSave(1, file);
            server.AnswerAll();
            loop.RunPending();

            Assert.AreEqual(2, file.Variables[0].ThrMinSel, "the answer must not overwrite the newer edit");
            Assert.IsTrue(store.HasUnsavedChanges(1, file));

            clock.Elapse();
            loop.RunPending();

            Assert.AreEqual(2, server.Requests.Count);
            Assert.AreEqual(2, server.Requests[1].Sent.Variables[0].ThrMinSel);
        }

        [Test]
        public void RunExclusiveAsync_SendsQueuedEditsFirstAndHoldsLaterSavesUntilItEnds()
        {
            File file = store.Merge(MakeProject(1, MakeFile(10))).Files[0];
            file.Variables[0].ThrMinSel = 1;
            store.QueueSave(1, file);

            TaskCompletionSource<bool> operation = new TaskCompletionSource<bool>();
            int requestsWhenOperationStarted = -1;
            Task exclusive = store.RunExclusiveAsync(1, file, () =>
            {
                requestsWhenOperationStarted = server.Requests.Count;
                return operation.Task;
            });
            server.AnswerAll();
            loop.RunPending();

            Assert.AreEqual(1, requestsWhenOperationStarted, "the queued edit must reach the server before the operation");

            file.Variables[0].ThrMinSel = 2;
            store.QueueSave(1, file);
            clock.Elapse();
            loop.RunPending();

            Assert.AreEqual(1, server.Requests.Count, "no save may start while the operation runs");

            operation.SetResult(true);
            loop.RunPending();

            Assert.AreEqual(2, server.Requests.Count);
            Assert.IsTrue(exclusive.IsCompleted);
        }

        [Test]
        public void SaveAllAsync_SendsRegisteredEditsOnly()
        {
            Project project = store.Merge(MakeProject(1, MakeFile(10), MakeFile(11)));
            project.Files[0].Variables[0].ThrMinSel = 4;
            store.QueueSave(1, project.Files[0]);
            // Changed without telling the store: a save would wipe the server's processed
            // result and render settings, so only registered edits may go out.
            project.Files[1].Variables[0].ThrMinSel = 9;

            store.SaveAllAsync(1);
            loop.RunPending();

            Assert.AreEqual(1, server.Requests.Count);
            Assert.AreEqual(10, server.Requests[0].Sent.Id);
        }

        [Test]
        public void AFailedSave_StaysUnsavedAndIsSentAgainOnTheNextSave()
        {
            File file = store.Merge(MakeProject(1, MakeFile(10))).Files[0];
            Exception reported = null;
            store.QueuedSaveFailed += (projectId, failedFile, error) => reported = error;

            file.Variables[0].ThrMinSel = 6;
            store.QueueSave(1, file);
            clock.Elapse();
            loop.RunPending();
            server.FailAll(new InvalidOperationException("server down"));
            loop.RunPending();

            Assert.IsNotNull(reported);
            Assert.IsTrue(store.HasUnsavedChanges(1, file));

            store.SaveAllAsync(1);
            loop.RunPending();

            Assert.AreEqual(2, server.Requests.Count);
            Assert.AreEqual(6, server.Requests[1].Sent.Variables[0].ThrMinSel);
        }

        [Test]
        public void AReadOlderThanASave_DoesNotUndoIt()
        {
            File file = store.Merge(MakeProject(1, MakeFile(10))).Files[0];

            // The reload goes out first...
            long readMark = store.ReadMark;
            Project staleAnswer = MakeProject(1, MakeFile(10));

            // ...then an edit is saved and confirmed while it is out.
            file.Variables[0].ThrMinSel = 4;
            store.SaveAsync(1, file);
            server.AnswerAll();
            loop.RunPending();

            store.Merge(staleAnswer, readMark);

            Assert.AreEqual(4, file.Variables[0].ThrMinSel, "an answer older than the save must not undo it");
        }

        [Test]
        public void DiscardFailedEdits_LetsTheNextMergeRestoreTheServerState()
        {
            File file = store.Merge(MakeProject(1, MakeFile(10))).Files[0];
            file.Variables[0].ThrMinSel = 4;
            Task save = store.SaveAsync(1, file);
            server.FailAll(new InvalidOperationException("refused"));
            loop.RunPending();

            Assert.IsTrue(save.IsFaulted);
            Assert.IsTrue(store.DiscardFailedEdits(1));

            store.Merge(MakeProject(1, MakeFile(10)));

            Assert.IsNull(file.Variables[0].ThrMinSel);
            Assert.IsFalse(store.HasUnsavedChanges(1, file));
        }

        [Test]
        public void Remove_DropsQueuedSaves()
        {
            File file = store.Merge(MakeProject(1, MakeFile(10))).Files[0];
            file.Variables[0].ThrMinSel = 5;
            store.QueueSave(1, file);

            store.Remove(1);
            clock.Elapse();
            loop.RunPending();

            Assert.AreEqual(0, server.Requests.Count);
            Assert.IsNull(store.Get(1));
        }

        private static Project MakeProject(int id, params File[] files)
        {
            return new Project { Id = id, Name = $"Project {id}", Files = files.ToList() };
        }

        private static File MakeFile(int id)
        {
            return new File
            {
                Id = id,
                Name = $"file{id}",
                Path = $"data/file{id}.hdf5",
                Processed = true,
                Variables = new List<Variable>
                {
                    new Variable { Name = "x", ThrMin = 0, ThrMax = 10, Selected = true, XAxis = true },
                    new Variable { Name = "y", ThrMin = 0, ThrMax = 10, Selected = true, YAxis = true },
                }
            };
        }

        /// <summary>The backend: keeps what each save sent and answers when told to.</summary>
        private sealed class FakeServer
        {
            public readonly List<Request> Requests = new List<Request>();

            public Task<File> Send(int projectId, File file)
            {
                // A copy, like the JSON body of a real request.
                Request request = new Request(file.DeepCopy());
                Requests.Add(request);
                return request.Reply.Task;
            }

            /// <summary>Answers like the backend: the file as sent, no longer processed.</summary>
            public void AnswerAll()
            {
                foreach (Request request in Requests.Where(r => !r.Reply.Task.IsCompleted).ToList())
                {
                    File answer = request.Sent.DeepCopy();
                    answer.Processed = false;
                    request.Reply.SetResult(answer);
                }
            }

            public void FailAll(Exception error)
            {
                foreach (Request request in Requests.Where(r => !r.Reply.Task.IsCompleted).ToList())
                {
                    request.Reply.SetException(error);
                }
            }

            public sealed class Request
            {
                public readonly File Sent;
                public readonly TaskCompletionSource<File> Reply = new TaskCompletionSource<File>();

                public Request(File sent)
                {
                    Sent = sent;
                }
            }
        }

        /// <summary>Delays that end when the test says so.</summary>
        private sealed class ManualClock
        {
            private readonly List<TaskCompletionSource<bool>> waiting = new List<TaskCompletionSource<bool>>();

            public Task Delay(TimeSpan duration, CancellationToken cancellationToken)
            {
                TaskCompletionSource<bool> delay = new TaskCompletionSource<bool>();
                cancellationToken.Register(() => delay.TrySetCanceled());
                waiting.Add(delay);
                return delay.Task;
            }

            public void Elapse()
            {
                List<TaskCompletionSource<bool>> due = new List<TaskCompletionSource<bool>>(waiting);
                waiting.Clear();
                foreach (TaskCompletionSource<bool> delay in due)
                {
                    delay.TrySetResult(true);
                }
            }
        }

        /// <summary>Runs posted continuations on the test thread, one at a time, when asked.</summary>
        private sealed class MainThreadLoop : SynchronizationContext, IDisposable
        {
            private readonly Queue<KeyValuePair<SendOrPostCallback, object>> posted = new Queue<KeyValuePair<SendOrPostCallback, object>>();
            private readonly SynchronizationContext previous;

            public MainThreadLoop()
            {
                previous = Current;
                SetSynchronizationContext(this);
            }

            public override void Post(SendOrPostCallback callback, object state)
            {
                lock (posted)
                {
                    posted.Enqueue(new KeyValuePair<SendOrPostCallback, object>(callback, state));
                }
            }

            public void RunPending()
            {
                while (true)
                {
                    KeyValuePair<SendOrPostCallback, object> next;
                    lock (posted)
                    {
                        if (posted.Count == 0)
                        {
                            return;
                        }
                        next = posted.Dequeue();
                    }
                    next.Key(next.Value);
                }
            }

            public void Dispose()
            {
                SetSynchronizationContext(previous);
            }
        }
    }
}
