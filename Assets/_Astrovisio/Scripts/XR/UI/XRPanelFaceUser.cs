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

namespace Astrovisio
{
    /// <summary>
    /// Keeps a panel's shell upright and turned towards the user, about the vertical only,
    /// turning it on the centre of the panel's surface rather than on the handle: tall, wide
    /// and growing panels alike stay in place and face the user squarely. Sits on the root
    /// of the shell, whose forward points away from the user.
    /// </summary>
    public class XRPanelFaceUser : MonoBehaviour
    {
        [Tooltip("How fast the panel turns towards the user.")]
        [SerializeField] private float turnSpeed = 5f;

        private XRPanelUITK panel;
        private Transform view;

        // After the grab has moved the shell. While it is held the grab sets the position,
        // so the panel turns on the handle in the hand instead.
        private void LateUpdate()
        {
            if (view == null)
            {
                Camera camera = Camera.main;
                if (camera == null)
                {
                    return;
                }
                view = camera.transform;
            }

            // The panel goes in after the shell is made (XRMenuPanel.ShowPanel).
            if (panel == null)
            {
                panel = GetComponentInChildren<XRPanelUITK>();
                if (panel == null)
                {
                    return;
                }
            }

            Vector3 centre = panel.SurfaceCentre;
            Vector3 away = Vector3.ProjectOnPlane(centre - view.position, Vector3.up);
            if (away.sqrMagnitude < 1e-6f)
            {
                return;
            }

            Quaternion current = transform.rotation;
            float ease = 1f - Mathf.Exp(-turnSpeed * Time.unscaledDeltaTime);
            Quaternion next = Quaternion.Slerp(current, Quaternion.LookRotation(away, Vector3.up), ease);

            // Turn about the surface centre: the shell's root moves round it.
            Quaternion turn = next * Quaternion.Inverse(current);
            transform.SetPositionAndRotation(centre + turn * (transform.position - centre), next);
        }
    }
}
