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
using NUnit.Framework;
using static Astrovisio.Tests.TestData;

namespace Astrovisio.Tests
{
    /// <summary>
    /// The model merges: a server answer is copied into the instances the views already hold,
    /// never swapped for new ones, and what the server dropped is dropped locally.
    /// </summary>
    public class ModelTests
    {
        // ===== Project =====

        [Test]
        public void ProjectUpdateFrom_UpdatesTheFilesAlreadyHeld()
        {
            Project local = MakeProject(1, MakeFile(10));
            File held = local.Files[0];
            File answer = MakeFile(10);
            answer.Name = "renamed";

            local.UpdateFrom(MakeProject(1, answer));

            Assert.AreSame(held, local.Files[0]);
            Assert.AreEqual("renamed", held.Name);
        }

        [Test]
        public void ProjectUpdateFrom_AddsNewFilesAsCopiesAndDropsGoneOnes()
        {
            Project local = MakeProject(1, MakeFile(10), MakeFile(20));
            File added = MakeFile(30);

            local.UpdateFrom(MakeProject(1, MakeFile(10), added));

            CollectionAssert.AreEqual(new[] { 10, 30 }, local.Files.ConvertAll(f => f.Id));
            Assert.AreNotSame(added, local.Files[1]);
        }

        [Test]
        public void ProjectUpdateFrom_LeavesKeptFilesAloneButStillDropsGoneOnes()
        {
            Project local = MakeProject(1, MakeFile(10), MakeFile(20));
            local.Files[0].Name = "edited";
            File answer = MakeFile(10);
            answer.Name = "server";

            local.UpdateFrom(MakeProject(1, answer), keepLocalFile: f => true);

            Assert.AreEqual("edited", local.Files[0].Name);
            Assert.IsNull(local.GetFile(20));
        }

        [Test]
        public void ProjectUpdateFrom_AnswerWithNoFiles_ClearsTheList()
        {
            Project local = MakeProject(1, MakeFile(10));
            List<File> held = local.Files;

            local.UpdateFrom(new Project { Id = 1, Files = null });

            Assert.AreSame(held, local.Files);
            Assert.AreEqual(0, local.Files.Count);
        }

        [Test]
        public void ProjectUpdateMetadataFrom_LeavesTheFilesAlone()
        {
            Project local = MakeProject(1, MakeFile(10));

            local.UpdateMetadataFrom(new Project { Id = 1, Name = "new name", Favourite = true, Files = null });

            Assert.AreEqual("new name", local.Name);
            Assert.IsTrue(local.Favourite);
            Assert.AreEqual(1, local.Files.Count);
        }

        // ===== File =====

        [Test]
        public void FileUpdateFrom_UpdatesHeldVariablesAddsCopiesDropsGoneOnes()
        {
            File local = MakeFile(10);
            Variable heldX = local.GetVariable("x");
            File answer = MakeFile(10);
            answer.GetVariable("x").ThrMinSel = 3;
            answer.Variables.RemoveAll(v => v.Name == "y");
            Variable mass = new Variable { Name = "mass", ThrMax = 1 };
            answer.Variables.Add(mass);

            local.UpdateFrom(answer);

            Assert.AreSame(heldX, local.GetVariable("x"));
            Assert.AreEqual(3, heldX.ThrMinSel);
            Assert.IsNull(local.GetVariable("y"));
            Assert.IsNotNull(local.GetVariable("mass"));
            Assert.AreNotSame(mass, local.GetVariable("mass"));
        }

        [Test]
        public void FileGetAxisVariable_FindsEachAxis()
        {
            File file = MakeFile(10);

            Assert.AreEqual("x", file.GetAxisVariable(Axis.X).Name);
            Assert.AreEqual("y", file.GetAxisVariable(Axis.Y).Name);
            Assert.AreEqual("z", file.GetAxisVariable(Axis.Z).Name);
        }

        [Test]
        public void FileDeepCopy_KeepsTheValuesAndSharesNothing()
        {
            File file = MakeFile(10, order: 3);
            file.Downsampling = 0.25f;
            file.GetVariable("x").ThrMinSel = 2;

            File copy = file.DeepCopy();
            copy.GetVariable("x").ThrMinSel = 9;

            Assert.AreEqual(10, copy.Id);
            Assert.AreEqual(3, copy.Order);
            Assert.AreEqual(0.25f, copy.Downsampling);
            Assert.IsTrue(copy.Processed);
            Assert.IsTrue(copy.GetVariable("x").XAxis);
            Assert.AreEqual(2, file.GetVariable("x").ThrMinSel);
        }

        // ===== Settings =====

        [Test]
        public void SettingsUpdateFrom_UpdatesHeldSettingsAddsCopiesDropsGoneOnes()
        {
            Settings local = new Settings
            {
                Variables = new List<Setting> { new Setting { Name = "x" }, new Setting { Name = "y" } }
            };
            Setting heldX = local.Variables[0];
            Setting mass = new Setting { Name = "mass" };

            local.UpdateFrom(new Settings
            {
                Path = "p",
                Noise = 0.1f,
                Variables = new List<Setting> { new Setting { Name = "x", Colormap = "viridis" }, mass }
            });

            Assert.AreEqual("p", local.Path);
            Assert.AreEqual(0.1f, local.Noise);
            Assert.AreSame(heldX, local.Variables[0]);
            Assert.AreEqual("viridis", heldX.Colormap);
            Assert.IsFalse(local.Variables.Exists(s => s.Name == "y"));
            Setting added = local.Variables.Find(s => s.Name == "mass");
            Assert.IsNotNull(added);
            Assert.AreNotSame(mass, added);
        }

        [Test]
        public void SettingsUpdateFrom_AnswerWithNoVariables_ClearsThem()
        {
            Settings local = new Settings { Variables = new List<Setting> { new Setting { Name = "x" } } };

            local.UpdateFrom(new Settings { Variables = null });

            Assert.AreEqual(0, local.Variables.Count);
        }

        [Test]
        public void SettingsSetDefaults_CoversSelectedVariablesWithTheirFullRange()
        {
            File file = MakeFile(10);
            file.GetVariable("z").Selected = false;
            file.GetVariable("x").ThrMinSel = 4; // a selection on the file is not a default
            Settings settings = new Settings { Noise = 0.7f, Variables = new List<Setting> { new Setting { Name = "old" } } };
            List<Setting> held = settings.Variables;

            settings.SetDefaults(file);

            Assert.AreSame(held, settings.Variables);
            CollectionAssert.AreEqual(new[] { "x", "y" }, settings.Variables.ConvertAll(s => s.Name));
            Assert.AreEqual(0f, settings.Noise);
            Assert.AreEqual(0, settings.Variables[0].ThrMinSel);
            Assert.AreEqual(10, settings.Variables[0].ThrMaxSel);
        }

        // ===== FileHistogram =====

        [Test]
        public void FileHistogram_ReadsTheBinsOfEachVariable()
        {
            FileHistogram histogram = JsonConvert.DeserializeObject<FileHistogram>(
                "{\"x\":[{\"bin_index\":0,\"bin_min\":0.5,\"bin_max\":1.5,\"count\":7}],\"y\":[]}");

            CollectionAssert.AreEquivalent(new[] { "x", "y" }, histogram.Keys);
            Assert.IsTrue(histogram.TryGet("x", out List<BinHistogram> bins));
            Assert.AreEqual(1, bins.Count);
            Assert.AreEqual(0.5, bins[0].FromValue);
            Assert.AreEqual(1.5, bins[0].ToValue);
            Assert.AreEqual(7, bins[0].Count);
            Assert.IsFalse(histogram.TryGet("mass", out _));
        }

        [Test]
        public void FileHistogram_FromAnEmptyAnswer_HasNoVariables()
        {
            FileHistogram histogram = JsonConvert.DeserializeObject<FileHistogram>("{}");

            CollectionAssert.IsEmpty(histogram.Keys);
        }
    }
}
