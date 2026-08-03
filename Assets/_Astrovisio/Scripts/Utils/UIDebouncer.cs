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
using UnityEngine.UIElements;

namespace Astrovisio
{
    public class UIDebouncer
    {
        private readonly VisualElement _owner;
        private readonly int _delayMs;
        private IVisualElementScheduledItem _scheduled;
        private Action _pending;

        public UIDebouncer(VisualElement owner, int delayMs)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _delayMs = Mathf.Max(0, delayMs);
        }

        public bool HasPending => _pending != null;

        public void Run(Action action)
        {
            _pending = action;

            // Cancella eventuale esecuzione pianificata
            _scheduled?.Pause();

            // Pianifica sul main thread tra _delayMs ms
            _scheduled = _owner.schedule
                .Execute(Invoke)
                .StartingIn(_delayMs);
        }

        /// <summary>
        /// Runs the pending action right away instead of waiting out the delay.
        /// </summary>
        /// <remarks>
        /// Call this at commit points - leaving the screen, starting an operation that
        /// depends on the change having been sent - so the debounce never delays work
        /// that is about to read the result. Does nothing when nothing is pending.
        /// </remarks>
        public void Flush()
        {
            if (_pending == null)
            {
                return;
            }

            _scheduled?.Pause();
            _scheduled = null;
            Invoke();
        }

        public void Cancel()
        {
            _pending = null;
            _scheduled?.Pause();
            _scheduled = null;
        }

        private void Invoke()
        {
            // Cleared before invoking so Flush is idempotent and a queued action cannot
            // run twice.
            Action action = _pending;
            _pending = null;
            action?.Invoke();
        }
    }
}
