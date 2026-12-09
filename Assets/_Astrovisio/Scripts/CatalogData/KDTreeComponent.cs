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

using UnityEngine;
using System.Threading.Tasks;
using CatalogData;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using System.Threading;
using Astrovisio;

public readonly struct PointDistance
{
    public readonly int index;
    public readonly float squaredDistance;

    public PointDistance(int index, float squaredDistance)
    {
        this.index = index;
        this.squaredDistance = squaredDistance;
    }

    public static bool operator ==(PointDistance a, PointDistance b)
    {
        return a.index == b.index && a.squaredDistance == b.squaredDistance;
    }

    public static bool operator !=(PointDistance a, PointDistance b)
    {
        return !(a == b);
    }

    public override bool Equals(object obj)
    {
        return obj is PointDistance other && this == other;
    }

    public override int GetHashCode()
    {
        return (index, squaredDistance).GetHashCode();
    }
}

public class KDTreeComponent : MonoBehaviour
{

    // Events
    public event Action OnInitializationPerformed;
    public event Action<float[]> OnSelectionPerformed;

    [Header("Area Selection Settings")]
    public SelectionMode selectionMode = SelectionMode.Sphere;
    public float selectionRadius = 0.05f; // For sphere selection
    public float selectionCubeHalfSize = 0.05f; // For cube selection
    public AggregationMode aggregationMode = AggregationMode.Average;
    public bool showSelectionGizmo = true;

    [Header("Transforms")]
    public Transform pointCloudTransform;
    public Transform controllerTransform;

    // private int[] xyz = new int[] { 0, 1, 2 };

    private KDTreeManager manager;
    private float[][] data;
    private PointDistance? nearest;
    private SelectionResult areaSelectionResult;
    private bool selecting = false;
    private bool computingAreaSelection = false;

    [Header("DataInspectors")]
    [SerializeField] private DataInspector pointDataInspectorPrefab;
    [SerializeField] private DataInspector areaSphereDataInspectorPrefab;
    [SerializeField] private DataInspector areaBoxDataInspectorPrefab;
    private DataInspector pointDataInspector;
    private DataInspector areaSphereDataInspector;
    private DataInspector areaBoxDataInspector;
    private DataInspector currentDataInspector;

    // Cached transform values for async operations
    private Vector3 cachedWorldScale;
    private bool needsScaleUpdate = true;

    [Header("Input Actions")]
    public InputActionProperty selectAction;

    private GameObject currentDataSelectionGameObject;
    private AstrovisioDataSetRenderer astrovisioDatasetRenderer;
    private Mapping mapping;

    private int[] visibilityArray;

    private CancellationTokenSource initializationCts;


    [ContextMenu("ComputeNearestPoint")]
    public async Task<PointDistance?> ComputeNearestPoint()
    {
        nearest = await ComputeNearestPoint(controllerTransform.position);
        return nearest;
    }

    [ContextMenu("ComputeAreaSelection")]
    public async Task<SelectionResult> ComputeAreaSelection()
    {
        areaSelectionResult = await ComputeAreaSelection(controllerTransform.position);
        return areaSelectionResult;
    }

    public bool IsComputingAreaSelection()
    {
        return computingAreaSelection;
    }

    /// <summary>True once the trees are built and a selection can run.</summary>
    public bool IsReady => manager != null;

    // The action is shared by every renderer: a reel change creates the new one before the
    // old one is destroyed, so disabling it here would switch it off for the new renderer.
    // Each component only adds and removes its own listener.
    private void OnEnable()
    {
        selectAction.action.Enable();
        selectAction.action.performed += OnSpacebarPressed;
    }

    private void OnDisable()
    {
        selectAction.action.performed -= OnSpacebarPressed;
    }

    private void Awake()
    {
        astrovisioDatasetRenderer = GetComponent<AstrovisioDataSetRenderer>();

        if (pointDataInspector == null)
        {
            pointDataInspector = Instantiate(pointDataInspectorPrefab);
            pointDataInspector.SetActiveState(false);
        }

        if (areaSphereDataInspector == null)
        {
            areaSphereDataInspector = Instantiate(areaSphereDataInspectorPrefab);
            areaSphereDataInspector.SetActiveState(false);
        }

        if (areaBoxDataInspector == null)
        {
            areaBoxDataInspector = Instantiate(areaBoxDataInspectorPrefab);
            areaBoxDataInspector.SetActiveState(false);
        }
    }

    private void Start()
    {
        if (XRManager.Instance.IsVRActive)
        {
            XRInputController xrInputController = FindFirstObjectByType<XRInputController>();
            controllerTransform = xrInputController.rightPokePoint;
        } else
        {
            CameraTarget cameraTarget = FindFirstObjectByType<CameraTarget>();
            controllerTransform = cameraTarget.transform;
        }
    }

    private void OnSpacebarPressed(InputAction.CallbackContext context)
    {
        _ = PerformSelection();
    }

    private GameObject CloneAndAttach(GameObject original, Transform newParent)
    {

        if (currentDataSelectionGameObject != null)
        {
            Destroy(currentDataSelectionGameObject);
        }

        if (original == null)
        {
            Debug.LogError("Original GameObject is null");
            return null;
        }

        if (newParent == null)
        {
            Debug.LogError("New parent Transform is null");
            return null;
        }

        GameObject cloned = Instantiate(original);

        cloned.transform.SetParent(newParent, true);

        currentDataSelectionGameObject = cloned;

        return cloned;
    }

    private async Task<SelectionResult> ComputeSelection()
    {
        Array.Clear(visibilityArray, 0, visibilityArray.Length);
        SelectionResult selectionResult = null;

        switch (selectionMode)
        {
            case SelectionMode.SinglePoint:
                nearest = await ComputeNearestPoint(controllerTransform.position);
                if (data == null)
                {
                    return null;
                }
                HashSet<int> indices = new HashSet<int>(new int[1] { nearest.Value.index });
                selectionResult = new SelectionResult
                {
                    SelectedIndices = indices,
                    SelectedArray = visibilityArray,
                    CenterPoint = GetNearestWorldSpaceCoordinates(nearest.Value.index),
                    SelectionRadius = 0,
                    AggregatedValues = AggregateData(indices),
                    SelectionMode = selectionMode
                };
                break;
            case SelectionMode.Sphere:
            case SelectionMode.Cube:
                selectionResult = await ComputeAreaSelection(controllerTransform.position);
                break;
        }
        return selectionResult;
    }

    public async Task<SelectionResult> PerformSelection()
    {
        // No dataset means no trees and no visibility array: ComputeSelection would
        // dereference both. Reachable by pressing select before a project is opened,
        // or after one is closed.
        // One selection at a time: they share visibilityArray, which each one clears.
        if (selecting || manager == null || data == null || visibilityArray == null)
        {
            return null;
        }

        selecting = true;
        try
        {
            return await RunSelection();
        }
        finally
        {
            selecting = false;
        }
    }

    private async Task<SelectionResult> RunSelection()
    {
        int[] visibility = visibilityArray;
        Vector3 positionAtAction = controllerTransform.position + Vector3.zero;
        // Quaternion rotationAtAction = controllerTransform.rotation * Quaternion.identity;
        SelectionResult result = await ComputeSelection();

        // The search runs off the main thread. Meanwhile a reel change or a closed project
        // can destroy this component or release its data: drop the stale result.
        if (this == null || result == null || !ReferenceEquals(visibilityArray, visibility))
        {
            return null;
        }
        areaSelectionResult = result;

        // Update Visible Items Array in shader
        astrovisioDatasetRenderer.UpdateDataVisibility(areaSelectionResult.SelectedArray);

        GameObject cloned;
        switch (selectionMode)
        {
            case SelectionMode.SinglePoint:
                cloned = CloneAndAttach(pointDataInspector.gameObject, gameObject.transform);
                cloned.transform.position = areaSelectionResult.CenterPoint;
                break;
            case SelectionMode.Sphere:
                cloned = CloneAndAttach(areaSphereDataInspector.gameObject, gameObject.transform);
                cloned.transform.position = positionAtAction + Vector3.zero;
                break;
            case SelectionMode.Cube:
                cloned = CloneAndAttach(areaBoxDataInspector.gameObject, gameObject.transform);
                cloned.transform.position = positionAtAction + Vector3.zero;
                break;
        }

        if (areaSelectionResult.SelectedIndices.Count > 0)
        {
            Debug.Log(string.Join(", ", areaSelectionResult.AggregatedValues));
        }

        OnSelectionPerformed?.Invoke(areaSelectionResult.AggregatedValues);

        return areaSelectionResult;
    }

    private void Update()
    {
        if (manager == null || controllerTransform == null || pointCloudTransform == null)
        {
            return;
        }

        // Update cached scale values if needed
        if (needsScaleUpdate || transform.hasChanged)
        {
            cachedWorldScale = pointCloudTransform.lossyScale;
            needsScaleUpdate = false;
        }

        HandleDataInspectorPosition();
        UpdateSelectionVisualizer();
    }

    public void SetControllerTransform(Transform controllerTransform)
    {
        this.controllerTransform = controllerTransform;
    }

    private void HandleDataInspectorPosition()
    {
        switch (selectionMode)
        {
            case SelectionMode.SinglePoint:
                if (pointDataInspector != null)
                {
                    pointDataInspector.transform.position = controllerTransform.transform.position;
                    pointDataInspector.transform.rotation = controllerTransform.transform.rotation;
                }
                break;
            case SelectionMode.Sphere:
                if (areaSphereDataInspector != null)
                {
                    areaSphereDataInspector.transform.position = controllerTransform.transform.position;
                    areaSphereDataInspector.transform.rotation = controllerTransform.transform.rotation;
                }
                break;
            case SelectionMode.Cube:
                if (areaBoxDataInspector != null)
                {
                    areaBoxDataInspector.transform.position = controllerTransform.transform.position;
                    areaBoxDataInspector.transform.rotation = controllerTransform.transform.rotation;
                }
                break;
        }
    }

    public async Task Initialize(float[][] pointData, Vector3 pivot)
    {
        // Abort any previous initialization
        CancelInitialization();

        // Create a new CancelationToken for this initialization
        initializationCts = new CancellationTokenSource();
        var token = initializationCts.Token;

        mapping = astrovisioDatasetRenderer.DataMapping.Mapping;
        data = pointData;
        int[] xyz = new int[] {
            mapping.X.SourceIndex,
            mapping.Y.SourceIndex,
            mapping.Z.SourceIndex
        };

        visibilityArray = new int[data[0].Length];

        try
        {
            manager = await Task.Run(() =>
            {

                return new KDTreeManager(data, pivot, xyz, visibilityArray, token);

            }, token);

            if (!Application.isPlaying)
            {
                return;
            }

            OnInitializationPerformed?.Invoke();
        }
        catch (OperationCanceledException)
        {
            Debug.LogWarning("KDTree initialization was cancelled");
            manager = null;
        }
        finally
        {
            if (initializationCts != null && !initializationCts.Token.IsCancellationRequested)
            {
                initializationCts.Dispose();
                initializationCts = null;
            }
        }

    }

    public void CancelInitialization()
    {
        if (initializationCts != null)
        {
            initializationCts.Cancel();
            initializationCts.Dispose();
            initializationCts = null;
        }
    }

    /// <summary>
    /// Drops the trees and every array built from the dataset.
    /// </summary>
    /// <remarks>
    /// The trees hold one node per point and <see cref="data"/> aliases the DataPack
    /// columns, so keeping this component loaded after a project is closed kept the
    /// whole dataset alive. Call this whenever the rendered dataset goes away.
    /// </remarks>
    public void ReleaseData()
    {
        CancelInitialization();

        manager = null;
        data = null;
        visibilityArray = null;
        mapping = null;
        nearest = null;
        areaSelectionResult = null;
        computingAreaSelection = false;
    }

    private void UpdateSelectionVisualizer()
    {

        if (currentDataInspector)
        {
            currentDataInspector.SetActiveState(false);
            currentDataInspector = null;
        }

        if (currentDataSelectionGameObject != null)
        {
            currentDataSelectionGameObject.GetComponent<MeshRenderer>().enabled = false;
        }

        if (!showSelectionGizmo) return;

        if (selectionMode == SelectionMode.SinglePoint && pointDataInspector != null)
        {
            pointDataInspector.transform.rotation = transform.rotation;
            currentDataInspector = pointDataInspector;
        }

        if (selectionMode == SelectionMode.Sphere && areaSphereDataInspector != null)
        {
            areaSphereDataInspector.transform.localScale = Vector3.one * selectionRadius;
            areaSphereDataInspector.transform.rotation = transform.rotation;
            currentDataInspector = areaSphereDataInspector;
        }

        if (selectionMode == SelectionMode.Cube && areaBoxDataInspector != null)
        {
            areaBoxDataInspector.transform.localScale = Vector3.one * selectionCubeHalfSize;
            areaBoxDataInspector.transform.rotation = transform.rotation;
            currentDataInspector = areaBoxDataInspector;
        }


        if (currentDataInspector != null)
        {

            currentDataInspector.SetActiveState(true);


            if (!astrovisioDatasetRenderer.DataMapping.isolateSelection && currentDataSelectionGameObject != null)
            {
                currentDataSelectionGameObject.GetComponent<MeshRenderer>().enabled = true;
            }
        }
    }

    public PointDistance? GetLastNearest()
    {
        return nearest;
    }

    public SelectionResult GetLastAreaSelection()
    {
        return areaSelectionResult;
    }

    public float[] GetDataInfo(int index)
    {
        if (data == null || data.Length == 0)
        {
            return null;
        }

        int rowCount = data.Length;
        float[] result = new float[rowCount];

        for (int i = 0; i < rowCount; i++)
        {
            result[i] = data[i][index];
        }

        return result;
    }

    private float[] AggregateData(HashSet<int> indices)
    {
        // Runs on a worker thread: ReleaseData can null the field meanwhile.
        float[][] data = this.data;
        if (data == null || data.Length == 0 || indices.Count == 0)
        {
            return null;
        }

        int rowCount = data.Length;
        float[] result = new float[rowCount];

        for (int row = 0; row < rowCount; row++)
        {
            var values = indices.Select(idx => data[row][idx]).ToList();

            switch (aggregationMode)
            {
                case AggregationMode.Average:
                    result[row] = values.Average();
                    break;
                case AggregationMode.Sum:
                    result[row] = values.Sum();
                    break;
                case AggregationMode.Min:
                    result[row] = values.Min();
                    break;
                case AggregationMode.Max:
                    result[row] = values.Max();
                    break;
                case AggregationMode.Median:
                    values.Sort();
                    int mid = values.Count / 2;
                    result[row] = values.Count % 2 == 0 ?
                        (values[mid - 1] + values[mid]) / 2f : values[mid];
                    break;
            }
        }

        return result;
    }

    public void SetDataInspectorVisibility(bool state)
    {
        if (currentDataInspector != null)
        {
            currentDataInspector.SetActiveState(state);
        }
    }

    public bool GetDataInspectorVisibility()
    {
        if (currentDataInspector != null)
        {
            MeshRenderer meshRenderer = currentDataInspector.GetComponent<MeshRenderer>();
            return meshRenderer.enabled;
        }
        return false;
    }

    public bool ToggleDataInspectorVisibility()
    {
        if (currentDataInspector != null)
        {
            MeshRenderer meshRenderer = currentDataInspector.GetComponent<MeshRenderer>();
            bool currentState = meshRenderer.enabled;
            meshRenderer.enabled = !currentState;
            return meshRenderer.enabled;
        }
        return false;
    }

    public Vector3 GetNearestWorldSpaceCoordinates(int? index)
    {
        if (pointCloudTransform == null)
        {
            return new Vector3();
        }

        int lastNearestIndex = index != null ? (int)index : nearest.Value.index;

        if (lastNearestIndex >= 0)
        {
            Vector3 pointOriginal = new Vector3(
                data[mapping.X.SourceIndex][lastNearestIndex],
                data[mapping.Y.SourceIndex][lastNearestIndex],
                data[mapping.Z.SourceIndex][lastNearestIndex]
            );

            pointOriginal = ApplyScaling(pointOriginal);
            pointOriginal = RemapPoint(pointOriginal);

            Vector3 worldPos = pointCloudTransform.TransformPoint(pointOriginal);
            return worldPos;
        }

        return new Vector3();
    }

    private Vector3 ApplyScaling(Vector3 point)
    {

        Mapping mapping = astrovisioDatasetRenderer.DataMapping.Mapping;

        switch (mapping.X.ScalingType)
        {
            case ScalingType.Sqrt:
                point.x = signed_sqrt(point.x);
                break;
            case ScalingType.Log:
                point.x = signed_log10(point.x);
                break;
        }

        switch (mapping.Y.ScalingType)
        {
            case ScalingType.Sqrt:
                point.y = signed_sqrt(point.y);
                break;
            case ScalingType.Log:
                point.y = signed_log10(point.y);
                break;
        }

        switch (mapping.Z.ScalingType)
        {
            case ScalingType.Sqrt:
                point.z = signed_sqrt(point.z);
                break;
            case ScalingType.Log:
                point.z = signed_log10(point.z);
                break;
        }

        return point;
    }

    private Vector3 RemapPoint(Vector3 point)
    {
        Mapping mapping = astrovisioDatasetRenderer.DataMapping.Mapping;

        point.x = RemapInverseUnclamped(
            point.x,
            new Vector2(mapping.X.DataMinVal, mapping.X.DataMaxVal),
            mapping.X.InverseMapping ? new Vector2(mapping.X.TargetMaxVal, mapping.X.TargetMinVal) : new Vector2(mapping.X.TargetMinVal, mapping.X.TargetMaxVal)
            );
        point.y = RemapInverseUnclamped(
            point.y,
            new Vector2(mapping.Y.DataMinVal, mapping.Y.DataMaxVal),
            mapping.Y.InverseMapping ? new Vector2(mapping.Y.TargetMaxVal, mapping.Y.TargetMinVal) : new Vector2(mapping.Y.TargetMinVal, mapping.Y.TargetMaxVal)
        );
        point.z = RemapInverseUnclamped(
            point.z,
            new Vector2(mapping.Z.DataMinVal, mapping.Z.DataMaxVal),
            mapping.Z.InverseMapping ? new Vector2(mapping.Z.TargetMaxVal, mapping.Z.TargetMinVal) : new Vector2(mapping.Z.TargetMinVal, mapping.Z.TargetMaxVal)
        );
        return point;
    }

    public async Task<PointDistance> ComputeNearestPoint(Vector3 point)
    {
        Vector3 queryPoint = TransformWorldToDataSpace(point);

        // Locals: ReleaseData can null the fields while the task runs.
        KDTreeManager tree = manager;
        int[] visibility = visibilityArray;
        (int index, float distanceSquared) tuple = await Task.Run(() => tree.FindNearest(queryPoint));
        PointDistance nearest = new PointDistance(tuple.index, tuple.distanceSquared);

        visibility[nearest.index] = 1;

        return nearest;
    }

    public async Task<SelectionResult> ComputeAreaSelection(Vector3 worldPoint)
    {
        Vector3 queryPoint = TransformWorldToDataSpace(worldPoint);

        // Calculate data space radius/size before entering the async task
        Vector3 dataSpaceSize = Vector3.zero;

        switch (selectionMode)
        {
            case SelectionMode.Sphere:
            case SelectionMode.Cube:
                dataSpaceSize = TransformRadiusToDataSpace(
                    (selectionMode == SelectionMode.Sphere ? selectionRadius : selectionCubeHalfSize) / 2
                );
                break;
        }

        HashSet<int> indices = null;

        // Copy values for use in async context. ReleaseData can null the fields meanwhile.
        var mode = selectionMode;
        var size = dataSpaceSize;
        KDTreeManager tree = manager;
        int[] visibility = visibilityArray;

        SelectionResult result = null;

        // TransformManipulator blocks grabbing while this is true: always reset it.
        computingAreaSelection = true;
        try
        {
            await Task.Run(() =>
            {
                switch (mode)
                {
                    case SelectionMode.Sphere:
                        indices = tree.FindPointsInEllipsoid(queryPoint, size);
                        break;

                    case SelectionMode.Cube:
                        indices = tree.FindPointsInBox(queryPoint, size);
                        break;

                    default:
                        indices = new HashSet<int>();
                        break;
                }

                result = new SelectionResult
                {
                    SelectedIndices = indices,
                    SelectedArray = visibility,
                    CenterPoint = queryPoint,
                    SelectionRadius = selectionMode == SelectionMode.Sphere ? selectionRadius : selectionCubeHalfSize,
                    SelectionMode = selectionMode
                };

                if (indices.Count > 0)
                {
                    result.AggregatedValues = AggregateData(indices);
                }
            });
        }
        finally
        {
            computingAreaSelection = false;
        }
        return result;
    }

    private Vector3 TransformWorldToDataSpace(Vector3 worldPoint)
    {
        // Transform from world space to local space of the point cloud
        Vector3 localPoint = pointCloudTransform.InverseTransformPoint(worldPoint);

        Vector3 result = new Vector3();

        // X axis
        result.x = TransformAxisToDataSpace(localPoint.x, astrovisioDatasetRenderer.DataMapping.Mapping.X);

        // Y axis
        result.y = TransformAxisToDataSpace(localPoint.y, astrovisioDatasetRenderer.DataMapping.Mapping.Y);

        // Z axis
        result.z = TransformAxisToDataSpace(localPoint.z, astrovisioDatasetRenderer.DataMapping.Mapping.Z);

        return result;
    }

    // Helper method to handle axis transformation with zero-crossing ranges
    private float TransformAxisToDataSpace(float localValue, MapFloatEntry entry)
    {

        Vector2 dataRange = new Vector2(entry.DataMinVal, entry.DataMaxVal);
        Vector2 targetRange = entry.InverseMapping ? new Vector2(entry.TargetMaxVal, entry.TargetMinVal) : new Vector2(entry.TargetMinVal, entry.TargetMaxVal);

        switch (entry.ScalingType)
        {
            case ScalingType.Linear:
                return RemapInverseUnclamped(localValue, targetRange, dataRange);

            case ScalingType.Log:
            case ScalingType.Sqrt:
                float scaledMin = ApplyScalingFunction(dataRange.x, entry.ScalingType);
                float scaledMax = ApplyScalingFunction(dataRange.y, entry.ScalingType);
                float unmappedScaled = RemapUnclamped(localValue, targetRange, new Vector2(scaledMin, scaledMax));
                return ApplyInverseScalingFunction(unmappedScaled, entry.ScalingType);

            default:
                return 0;
        }

    }

    // Helper function to apply scaling
    private float ApplyScalingFunction(float value, ScalingType scalingType)
    {
        switch (scalingType)
        {
            case ScalingType.Log:
                return signed_log10(value);
            case ScalingType.Sqrt:
                return signed_sqrt(value);
            default:
                return value;
        }
    }

    // Helper function to apply inverse scaling
    private float ApplyInverseScalingFunction(float value, ScalingType scalingType)
    {
        switch (scalingType)
        {
            case ScalingType.Log:
                return inverse_signed_log10(value);
            case ScalingType.Sqrt:
                return inverse_signed_sqrt(value);
            default:
                return value;
        }
    }

    private Vector3 TransformRadiusToDataSpace(float worldRadius)
    {
        Vector3 center = TransformWorldToDataSpace(controllerTransform.position);

        Vector3[] spherePoints = GenerateSphereSamplePoints(controllerTransform.position, worldRadius);

        float maxRadiusX = 0, maxRadiusY = 0, maxRadiusZ = 0;

        foreach (var worldPoint in spherePoints)
        {
            Vector3 transformedPoint = TransformWorldToDataSpace(worldPoint);
            Vector3 diff = transformedPoint - center;

            maxRadiusX = Mathf.Max(maxRadiusX, Mathf.Abs(diff.x));
            maxRadiusY = Mathf.Max(maxRadiusY, Mathf.Abs(diff.y));
            maxRadiusZ = Mathf.Max(maxRadiusZ, Mathf.Abs(diff.z));
        }

        return new Vector3(maxRadiusX, maxRadiusY, maxRadiusZ);
    }

    private Vector3[] GenerateSphereSamplePoints(Vector3 center, float radius)
    {
        var points = new List<Vector3>();

        int fibonacciSamples = 64;

        for (int i = 0; i < fibonacciSamples; i++)
        {
            float y = 1 - 2f * i / (fibonacciSamples - 1f);
            float radiusAtY = Mathf.Sqrt(1 - y * y);

            float theta = Mathf.PI * (1 + Mathf.Sqrt(5)) * i;

            float x = Mathf.Cos(theta) * radiusAtY;
            float z = Mathf.Sin(theta) * radiusAtY;

            Vector3 direction = new Vector3(x, y, z);
            points.Add(center + direction * radius);
        }

        points.Add(center + Vector3.right * radius);
        points.Add(center - Vector3.right * radius);
        points.Add(center + Vector3.up * radius);
        points.Add(center - Vector3.up * radius);
        points.Add(center + Vector3.forward * radius);
        points.Add(center - Vector3.forward * radius);
        points.Add(center + new Vector3(1, 0, 1).normalized * radius);    // 45°
        points.Add(center + new Vector3(1, 0, -1).normalized * radius);   // -45°
        points.Add(center + new Vector3(-1, 0, 1).normalized * radius);   // 135°
        points.Add(center + new Vector3(-1, 0, -1).normalized * radius);  // -135°

        for (int i = 0; i < 12; i++) // Ogni 30°
        {
            float angle = i * 30f * Mathf.Deg2Rad;
            Vector3 direction = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            points.Add(center + direction * radius);
        }

        float[] elevations = { 15f, 30f, 45f, 60f, 75f };
        foreach (float elevation in elevations)
        {
            float elevRad = elevation * Mathf.Deg2Rad;
            float y = Mathf.Sin(elevRad);
            float radiusAtElev = Mathf.Cos(elevRad);

            for (int i = 0; i < 8; i++)
            {
                float azimuth = i * 45f * Mathf.Deg2Rad;
                Vector3 direction = new Vector3(
                    Mathf.Cos(azimuth) * radiusAtElev,
                    y,
                    Mathf.Sin(azimuth) * radiusAtElev
                );
                points.Add(center + direction * radius);
                direction.y = -y;
                points.Add(center + direction * radius);
            }
        }

        return points.ToArray();
    }

    public float InverseLerpUnclamped(float a, float b, float value)
    {
        if (Mathf.Approximately(a, b))
        {
            return 0f;
        }

        return (value - a) / (b - a);
    }

    private float RemapInverse(float val, Vector2 from, Vector2 to)
    {
        float t = Mathf.InverseLerp(from.x, from.y, val);
        return Mathf.Lerp(to.x, to.y, t);
    }

    private float RemapInverseUnclamped(float val, Vector2 from, Vector2 to)
    {
        float t = InverseLerpUnclamped(from.x, from.y, val);
        return Mathf.LerpUnclamped(to.x, to.y, t);
    }

    private float RemapUnclamped(float value, Vector2 fromRange, Vector2 toRange)
    {
        if (Mathf.Approximately(fromRange.y, fromRange.x))
        {
            return toRange.x;
        }

        float t = (value - fromRange.x) / (fromRange.y - fromRange.x);
        return toRange.x + t * (toRange.y - toRange.x);
    }

    private float signed_log10(float x, float scale = 1f)
    {
        return Math.Sign(x) * (float)Math.Log10(1 + Math.Abs(x) / scale);
    }

    private float inverse_signed_log10(float y, float scale = 1f)
    {
        return Math.Sign(y) * scale * ((float)Math.Pow(10, Math.Abs(y)) - 1);
    }

    private float signed_sqrt(float x, float scale = 1f)
    {
        return Math.Sign(x) * (float)Math.Sqrt(Math.Abs(x) / scale);
    }

    private float inverse_signed_sqrt(float y, float scale = 1f)
    {
        return Math.Sign(y) * scale * (y * y);
    }

    private void OnDestroy()
    {
        if (pointDataInspector != null)
        {
            Destroy(pointDataInspector.gameObject);
        }
        if (areaSphereDataInspector != null)
        {
            Destroy(areaSphereDataInspector.gameObject);
        }
        if (areaBoxDataInspector != null)
        {
            Destroy(areaBoxDataInspector.gameObject);
        }

        // Aborts any KDTree initialization in progress and drops the trees
        ReleaseData();
    }

    private void OnDrawGizmosSelected()
    {
        if (controllerTransform == null) return;

        Gizmos.color = new Color(0, 1, 0, 0.3f);

        switch (selectionMode)
        {
            case SelectionMode.Sphere:
                Gizmos.DrawWireSphere(controllerTransform.position, selectionRadius);
                break;

            case SelectionMode.Cube:
                Gizmos.DrawWireCube(controllerTransform.position, Vector3.one * (selectionCubeHalfSize * 2));
                break;
        }
    }
}