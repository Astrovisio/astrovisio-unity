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
using UnityEngine.UIElements;

namespace Astrovisio
{
    /// <summary>
    /// A world-space UI Toolkit panel of the XR menu: a desktop component and its controller
    /// in a UIDocument, opened docked beside the menu or in a grabbable shell in the scene.
    /// Sits next to the panel's UIDocument.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public abstract class XRPanelUITK : MonoBehaviour
    {
        [Tooltip("What closing the panel destroys: the grabbable shell around it. Empty means this GameObject.")]
        [SerializeField] private GameObject windowRoot;

        private Button closeButton;

        /// <summary>The GameObject that makes up the whole window, handle included.</summary>
        public GameObject WindowRoot
        {
            get => windowRoot != null ? windowRoot : gameObject;
            set => windowRoot = value;
        }

        protected UIDocument Document { get; private set; }

        /// <summary>
        /// The centre of the panel's surface in world space, as it is now: it follows the
        /// panel when it grows (the settings detail). The pivot is the top-left corner
        /// (<see cref="Attach"/>), 100 pixels to a unit.
        /// </summary>
        public Vector3 SurfaceCentre
        {
            get
            {
                Vector2 size = Document.worldSpaceSize;
                return transform.TransformPoint(new Vector3(size.x / 200f, -size.y / 200f, 0f));
            }
        }

        // UIDocument builds its tree in its own OnEnable, which runs first, so the
        // elements exist here; it rebuilds them on every enable, hence no Awake.
        private void OnEnable()
        {
            Document = GetComponent<UIDocument>();
            VisualElement root = Document.rootVisualElement;

            // No keyboard in VR: fields show values, sliders and buttons set them.
            root.Query<FloatField>().ForEach(ShowAsValue);
            root.Query<DoubleField>().ForEach(ShowAsValue);

            closeButton = root.Q<Button>("CloseButton");
            if (closeButton != null)
            {
                closeButton.clicked += Close;
            }

            Bind(root);
        }

        private void OnDisable()
        {
            Unbind();

            if (closeButton != null)
            {
                closeButton.clicked -= Close;
            }
        }

        /// <summary>Creates the desktop controller on the panel's freshly built tree.</summary>
        /// <summary>
        /// Makes <paramref name="field"/> a read-only value, drawn like the reel label
        /// (.xr-value in XRPanel.uss). The ray passes through it: no caret, no selection.
        /// </summary>
        private static void ShowAsValue<T>(TextInputBaseField<T> field)
        {
            field.isReadOnly = true;
            field.AddToClassList("xr-value");
            field.Query().ForEach(element => element.pickingMode = PickingMode.Ignore);
        }

        protected abstract void Bind(VisualElement root);

        /// <summary>Releases what <see cref="Bind"/> subscribed to. Runs on close too.</summary>
        protected abstract void Unbind();

        /// <summary>
        /// Puts the panel on <paramref name="anchor"/>. Docked, its top-left corner sits on the
        /// anchor, beside the menu; in a shell, its bottom edge is centred on the anchor, above
        /// the handle. Either way the top-left corner is the pivot, so the panel stays put if it
        /// grows (the settings detail).
        /// </summary>
        public void Attach(Transform anchor, bool docked)
        {
            transform.SetParent(anchor, false);
            Document.pivot = Pivot.TopLeft;

            // 100 pixels to a unit, in the anchor's scale.
            float halfWidth = Document.worldSpaceSize.x / 200f;
            float height = Document.worldSpaceSize.y / 100f;
            transform.localPosition = docked ? Vector3.zero : new Vector3(-halfWidth, height, 0f);
            transform.localRotation = Quaternion.identity;
            transform.localScale = Vector3.one;
        }

        public void Close()
        {
            // Delayed like the uGUI panels: the click has to finish before the panel goes.
            Destroy(WindowRoot, 0.1f);
        }

    }

}
