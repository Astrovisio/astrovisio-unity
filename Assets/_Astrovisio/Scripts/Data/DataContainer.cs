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
using UnityEngine;

namespace Astrovisio
{
    public class DataContainer
    {
        public DataPack DataPack { private set; get; }
        public Project Project { private set; get; }
        public File File { private set; get; }

        // Axis
        public int XAxisIndex { private set; get; }
        public int YAxisIndex { private set; get; }
        public int ZAxisIndex { private set; get; }
        public string XAxisName { private set; get; }
        public string YAxisName { private set; get; }
        public string ZAxisName { private set; get; }


        // Threshold
        public float XMinThreshold { private set; get; }
        public float XMaxThreshold { private set; get; }
        public float YMinThreshold { private set; get; }
        public float YMaxThreshold { private set; get; }
        public float ZMinThreshold { private set; get; }
        public float ZMaxThreshold { private set; get; }

        // Utils
        /// <summary>
        /// Column-major view of the data, <c>[column][row]</c>.
        /// </summary>
        /// <remarks>
        /// The DataPack is already stored this way, so this is the same arrays, not a
        /// copy. It used to be transposed from row-major doubles on load, which cost a
        /// full second copy of the dataset.
        /// </remarks>
        public float[][] TransposedData => DataPack.ColumnValues;
        public int PointCount { private set; get; }
        public Vector3 MinPoint { private set; get; }
        public Vector3 MaxPoint { private set; get; }
        public Vector3 Center { private set; get; }

#nullable enable
        public DataContainer(DataPack dataPack, Project? project, File? file)
        {
            DataPack = dataPack ?? throw new ArgumentNullException(nameof(dataPack));
            Project = project;
            File = file;
            if (File != null)
            {
                File.ProcessedPoints = DataPack.RowCount;
            }


            InitAxis();
            InitMinMax();
            InitCenter();
            InitAxisThreshold();
        }
#nullable disable

        private void InitAxisThreshold()
        {
            if (Project != null)
                foreach (Variable variable in File.Variables)
                {
                    // Debug.Log(param.Key + " " + param.Value);
                    if (variable.Selected)
                    {
                        if (variable.XAxis)
                        {
                            // Debug.LogError("@@@ X");
                            // Debug.LogError(variable.ThrMinSel);
                            // Debug.LogError(variable.ThrMaxSel);
                            XMinThreshold = (float)(variable.ThrMinSel ?? variable.ThrMin);
                            XMaxThreshold = (float)(variable.ThrMaxSel ?? variable.ThrMax);
                        }
                        else if (variable.YAxis)
                        {
                            // Debug.LogError("@@@ Y");
                            // Debug.LogError(variable.ThrMinSel);
                            // Debug.LogError(variable.ThrMaxSel);
                            YMinThreshold = (float)(variable.ThrMinSel ?? variable.ThrMin);
                            YMaxThreshold = (float)(variable.ThrMaxSel ?? variable.ThrMax);
                        }
                        else if (variable.ZAxis)
                        {
                            // Debug.LogError("@@@ Z");
                            // Debug.LogError(variable.ThrMinSel);
                            // Debug.LogError(variable.ThrMaxSel);
                            ZMinThreshold = (float)(variable.ThrMinSel ?? variable.ThrMin);
                            ZMaxThreshold = (float)(variable.ThrMaxSel ?? variable.ThrMax);
                        }
                    }
                }
        }

        private void InitAxis()
        {
            if (Project == null)
            {
                XAxisIndex = 0;
                YAxisIndex = 1;
                ZAxisIndex = 2;
                return;
            }

            XAxisName = "";
            YAxisName = "";
            ZAxisName = "";

            foreach (Variable variable in File.Variables)
            {
                if (variable.XAxis)
                {
                    // Debug.Log("x: " + variable.Name);
                    XAxisName = variable.Name;
                }
                else if (variable.YAxis)
                {
                    // Debug.Log("y: " + variable.Name);
                    YAxisName = variable.Name;
                }
                else if (variable.ZAxis)
                {
                    // Debug.Log("z: " + variable.Name);
                    ZAxisName = variable.Name;
                }
            }
            // Debug.Log("XAxisName: " + XAxisName);
            // Debug.Log("YAxisName: " + YAxisName);
            // Debug.Log("ZAxisName: " + ZAxisName);

            for (int i = 0; i < DataPack.Columns.Length; i++)
            {
                if (DataPack.Columns[i] == XAxisName)
                {
                    XAxisIndex = i;
                }
                else if (DataPack.Columns[i] == YAxisName)
                {
                    YAxisIndex = i;
                }
                else if (DataPack.Columns[i] == ZAxisName)
                {
                    ZAxisIndex = i;
                }
            }
            // Debug.Log("XAxisIndex: " + XAxisIndex);
            // Debug.Log("YAxisIndex: " + YAxisIndex);
            // Debug.Log("ZAxisIndex: " + ZAxisIndex);
        }


        private void InitMinMax()
        {
            if (DataPack.ColumnValues == null || DataPack.RowCount == 0)
            {
                throw new InvalidOperationException("No data rows available.");
            }

            // One column at a time: sequential over each axis array rather than
            // striding across rows.
            float[] xs = DataPack.Column(XAxisIndex);
            float[] ys = DataPack.Column(YAxisIndex);
            float[] zs = DataPack.Column(ZAxisIndex);

            Vector3 min = new Vector3(xs[0], ys[0], zs[0]);
            Vector3 max = min;

            for (int i = 1; i < DataPack.RowCount; i++)
            {
                if (xs[i] < min.x) min.x = xs[i]; else if (xs[i] > max.x) max.x = xs[i];
                if (ys[i] < min.y) min.y = ys[i]; else if (ys[i] > max.y) max.y = ys[i];
                if (zs[i] < min.z) min.z = zs[i]; else if (zs[i] > max.z) max.z = zs[i];
            }

            MinPoint = min;
            MaxPoint = max;
            PointCount = DataPack.RowCount;

            // Debug.Log(MinPoint);
            // Debug.Log(MaxPoint);
            // Debug.Log(PointCount);
        }


        private void InitCenter()
        {
            Center = (MinPoint + MaxPoint) / 2f;
        }

        // private Vector3 ToVector3(double[] row)
        // {
        //     if (row.Length < 3)
        //     {
        //         throw new ArgumentException("Each row must have at least 3 values (x, y, z).");
        //     }

        //     return new Vector3((float)row[0], (float)row[1], (float)row[2]);
        // }

        public Vector3[] GetProportionalScaledData(float cubeDim)
        {
            Vector3[] scaled = new Vector3[PointCount];
            Vector3 center = Center;
            Vector3 extents = MaxPoint - MinPoint;

            float maxExtent = Mathf.Max(extents.x, extents.y, extents.z);
            float scale = cubeDim / Mathf.Max(maxExtent, 1e-6f);

            string xAxisName = "";
            string yAxisName = "";
            string zAxisName = "";
            if (Project != null)
                foreach (Variable variable in File.Variables)
                {
                    // Debug.Log($"Parametro: {paramName}");
                    // Debug.Log($"Valore: {param.XAxis}");

                    if (variable.XAxis)
                    {
                        xAxisName = variable.Name;
                    }
                    else if (variable.YAxis)
                    {
                        yAxisName = variable.Name;
                    }
                    else if (variable.ZAxis)
                    {
                        zAxisName = variable.Name;
                    }
                }
            // Debug.Log("xAxisName: " + xAxisName);
            // Debug.Log("yAxisName: " + yAxisName);
            // Debug.Log("zAxisName: " + zAxisName);

            int xAxis = 0;
            int yAxis = 0;
            int zAxis = 0;
            for (int i = 0; i < DataPack.Columns.Length; i++)
            {
                if (DataPack.Columns[i] == xAxisName)
                {
                    xAxis = i;
                }
                else if (DataPack.Columns[i] == yAxisName)
                {
                    yAxis = i;
                }
                else if (DataPack.Columns[i] == zAxisName)
                {
                    zAxis = i;
                }
            }
            // Debug.Log("xAxis: " + xAxis);
            // Debug.Log("yAxis: " + yAxis);
            // Debug.Log("zAxis: " + zAxis);


            float[] xs = DataPack.Column(xAxis);
            float[] ys = DataPack.Column(yAxis);
            float[] zs = DataPack.Column(zAxis);

            for (int i = 0; i < PointCount; i++)
            {
                Vector3 p = new Vector3(xs[i], ys[i], zs[i]);
                Vector3 centered = p - center;
                scaled[i] = centered * scale;
            }
            return scaled;
        }

    }

}
