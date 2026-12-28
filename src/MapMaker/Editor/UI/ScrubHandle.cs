using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MapMaker.Editor.UI
{
    /// <summary>A label dragged left or right with the left button to change a value.</summary>
    public sealed class ScrubHandle : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public Action Began;
        /// <summary>Screen pixels right of where the drag started.</summary>
        public Action<float> Dragged;
        /// <summary>Once per drag: on release, or when the handle is disabled during it.</summary>
        public Action Ended;

        private bool _dragging;
        private float _start;

        public void OnBeginDrag(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left) return;
            _dragging = true;
            _start = e.position.x;
            UiKit.Safe("scrub start", () => Began?.Invoke());
        }

        public void OnDrag(PointerEventData e)
        {
            if (_dragging && e.button == PointerEventData.InputButton.Left)
                UiKit.Safe("scrub", () => Dragged?.Invoke(e.position.x - _start));
        }

        public void OnEndDrag(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left) End();
        }

        private void OnDisable() => End();

        private void End()
        {
            if (!_dragging) return;
            _dragging = false;
            UiKit.Safe("scrub end", () => Ended?.Invoke());
        }
    }
}
