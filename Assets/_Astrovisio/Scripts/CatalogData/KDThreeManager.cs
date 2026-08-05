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
using UnityEngine;
using System.Threading.Tasks;
using System;
using System.Threading;
using System.Collections.Concurrent;

public class KDTreeManager
{
    private KDTree[] trees = new KDTree[8];
    private Vector3 pivot;
    private float[][] data;
    private int[] xyz;
    private int[] visibilityArray;
    private CancellationToken cancellationToken;

    public KDTreeManager(float[][] data, Vector3 pivot, int[] xyz, int[] visibilityArray, CancellationToken token = default)
    {
        this.data = data;
        this.pivot = pivot;
        this.xyz = xyz;
        this.visibilityArray = visibilityArray;
        this.cancellationToken = token;
        BuildTrees();
    }

    /// <summary>
    /// Splits the points into the eight octants around the pivot, then builds one tree
    /// per octant.
    /// </summary>
    /// <remarks>
    /// Counts first, then fills exactly sized arrays. The buckets used to be
    /// HashSet&lt;int&gt; each preallocated for the whole dataset, so eight sets reserved
    /// eight times the space the split needs (~128 bytes per point) to hold one index
    /// per point in total. Indices are unique by construction, so a set was never
    /// needed either.
    /// </remarks>
    private void BuildTrees()
    {
        int N = data[0].Length;
        float[] xs = data[xyz[0]];
        float[] ys = data[xyz[1]];
        float[] zs = data[xyz[2]];

        int[] counts = new int[8];
        for (int i = 0; i < N; i++)
        {
            // Check if the operation should be aboreted
            if ((i & 0x3FF) == 0)  // i % 1024 == 0, but faster
                cancellationToken.ThrowIfCancellationRequested();

            counts[GetOctant(xs[i], ys[i], zs[i])]++;
        }

        int[][] buckets = new int[8][];
        for (int octant = 0; octant < 8; octant++)
        {
            buckets[octant] = new int[counts[octant]];
        }

        int[] cursors = new int[8];
        for (int i = 0; i < N; i++)
        {
            if ((i & 0x3FF) == 0)
                cancellationToken.ThrowIfCancellationRequested();

            int octant = GetOctant(xs[i], ys[i], zs[i]);
            buckets[octant][cursors[octant]++] = i;
        }

        Parallel.For(0, 8, i =>
        {
            trees[i] = new KDTree(data, buckets[i], xyz, visibilityArray, cancellationToken);
        });
    }

    private int GetOctant(Vector3 point)
    {
        return GetOctant(point.x, point.y, point.z);
    }

    /// <remarks>
    /// Component overload so the per-point split does not build a Vector3 per point.
    /// </remarks>
    private int GetOctant(float x, float y, float z)
    {
        int idx = 0;
        if (x < pivot.x) idx |= 1;
        if (y < pivot.y) idx |= 2;
        if (z < pivot.z) idx |= 4;
        return idx;
    }

    public (int index, float distanceSquared) FindNearest(Vector3 query)
    {
        int octant = GetOctant(query);
        return trees[octant].FindNearest(query);
    }

    public List<(int index, float distanceSquared)> FindKNearest(Vector3 query, int k)
    {
        var heap = new MaxHeap<(int, float)>();
        for (int i = 0; i < 8; i++)
        {
            var results = trees[i].FindKNearest(query, k);
            foreach (var res in results)
            {
                if (heap.Count < k)
                    heap.Enqueue(res, res.Item2);
                else if (res.Item2 < heap.PeekPriority())
                {
                    heap.Dequeue();
                    heap.Enqueue(res, res.Item2);
                }
            }
        }

        var list = new List<(int, float)>(heap.Count);
        while (heap.Count > 0)
            list.Add(heap.Dequeue());

        list.Sort((a, b) => a.Item2.CompareTo(b.Item2));
        return list;
    }

    public HashSet<int> FindPointsInEllipsoid(Vector3 center, Vector3 radii)
    {
        var localSets = new HashSet<int>[8];

        // Check which octants the ellipsoid intersects
        Parallel.For(0, 8, i =>
        {
            if (AreaIntersectsOctant(center, radii, i))
            {
                var results = trees[i].FindPointsInEllipsoid(center, radii);
                localSets[i] = results;
            }
        });

        // Merge finale (single-threaded)
        var allResults = new HashSet<int>();
        foreach (var set in localSets)
        {
            if (set != null)
                allResults.UnionWith(set);
        }
        return allResults;
    }

    public HashSet<int> FindPointsInBox(Vector3 center, Vector3 halfSizes)
    {
        var localSets = new HashSet<int>[8];

        // Check which octants the ellipsoid intersects
        Parallel.For(0, 8, i =>
        {
            if (AreaIntersectsOctant(center, halfSizes, i))
            {
                var results = trees[i].FindPointsInBox(center, halfSizes);
                localSets[i] = results;
            }
        });

        // Merge finale (single-threaded)
        var allResults = new HashSet<int>();
        foreach (var set in localSets)
        {
            if (set != null)
                allResults.UnionWith(set);
        }
        return allResults;
    }

    private bool AreaIntersectsOctant(Vector3 center, Vector3 radii, int octantIndex)
    {
        // Calculate octant bounds based on pivot
        Vector3 octantMin = new Vector3(
            (octantIndex & 1) != 0 ? float.MinValue : pivot.x,
            (octantIndex & 2) != 0 ? float.MinValue : pivot.y,
            (octantIndex & 4) != 0 ? float.MinValue : pivot.z
        );

        Vector3 octantMax = new Vector3(
            (octantIndex & 1) != 0 ? pivot.x : float.MaxValue,
            (octantIndex & 2) != 0 ? pivot.y : float.MaxValue,
            (octantIndex & 4) != 0 ? pivot.z : float.MaxValue
        );

        // Check ellipsoid-AABB intersection
        Vector3 closest = Vector3.Max(octantMin, Vector3.Min(center, octantMax));
        Vector3 distance = closest - center;

        // Normalize by radii for ellipsoid test
        float normalizedDistSq = (distance.x * distance.x) / (radii.x * radii.x) +
                                (distance.y * distance.y) / (radii.y * radii.y) +
                                (distance.z * distance.z) / (radii.z * radii.z);

        return normalizedDistSq <= 1.0f;
    }

}