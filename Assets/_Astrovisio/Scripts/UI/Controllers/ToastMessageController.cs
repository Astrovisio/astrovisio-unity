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

using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

namespace Astrovisio
{
    public class ToastMessageController
    {
        // A toast is a few lines of text. Anything longer is a bug upstream, and
        // handing a huge string to the UITK text layout throws OutOfMemory before
        // it ever gets a chance to be drawn.
        private const int MaxMessageLength = 500;

        public VisualElement Root { get; }

        private VisualElement successToastMessage;
        private VisualElement errorToastMessage;

        public ToastMessageController(VisualElement root)
        {
            Root = root;
            Root.pickingMode = PickingMode.Ignore;

            successToastMessage = Root.Q<VisualElement>("ContainerSuccess");
            errorToastMessage = Root.Q<VisualElement>("ContainerError");
        }

        public void SetToastSuccessMessage(string message)
        {
            // Debug.Log($"SetToastSuccessMessage: {message}");
            Label successToastMessageLabel = successToastMessage.Q<Label>();
            successToastMessageLabel.text = Clamp(message);
            successToastMessage.AddToClassList("active");
            RemoveClassAfterDelay(successToastMessage, 4);
        }

        public void SetToastErrorMessage(string message)
        {
            // Debug.Log($"SetToastErrorMessage: {message}");
            Label errorToastMessageLabel = errorToastMessage.Q<Label>();
            errorToastMessageLabel.text = Clamp(message);
            errorToastMessage.AddToClassList("active");
            RemoveClassAfterDelay(errorToastMessage, 4);
        }

        private static string Clamp(string message)
        {
            if (string.IsNullOrEmpty(message) || message.Length <= MaxMessageLength)
            {
                return message;
            }

            Debug.LogWarning($"[ToastMessageController] Truncated a {message.Length}-character message.");
            return message.Substring(0, MaxMessageLength) + "...";
        }

        private async void RemoveClassAfterDelay(VisualElement element, int seconds)
        {
            await Task.Delay(seconds * 1000);
            element.RemoveFromClassList("active");
        }

    }

}
