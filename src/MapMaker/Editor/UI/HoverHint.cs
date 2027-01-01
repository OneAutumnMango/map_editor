using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MapMaker.Editor.UI
{
    /// <summary>A short explanation beside a row while the pointer is over it.</summary>
    public sealed class HoverHint : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private const float Width = 260, Pad = 10, Gap = 8;

        public RectTransform Root;
        public string Message;
        private GameObject _box;

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (_box || !Root) return;
            var bg = UiKit.Panel(Root, "Hint", UiKit.SubPanelColor);
            bg.raycastTarget = false; // must not take the pointer off the row
            _box = bg.gameObject;
            var text = UiKit.Text(bg.transform, Message, 14, TextAlignmentOptions.TopLeft);
            text.enableWordWrapping = true;
            text.overflowMode = TextOverflowModes.Overflow;
            UiKit.Stretch(text.rectTransform, Pad, Pad, Pad, Pad);
            float height = text.GetPreferredValues(Message, Width - 2 * Pad, 0).y + 2 * Pad;

            // Left of the row, or right of it where the left has no room.
            var corners = new Vector3[4]; // bottom left, top left, top right, bottom right
            ((RectTransform)transform).GetWorldCorners(corners);
            Vector2 left = Root.InverseTransformPoint(corners[1]), right = Root.InverseTransformPoint(corners[2]);
            bool fits = left.x - Gap - Width >= Root.rect.xMin;
            var at = fits ? left - new Vector2(Gap, 0) : right + new Vector2(Gap, 0);
            var middle = new Vector2(0.5f, 0.5f);
            UiKit.Anchor(bg.rectTransform, middle, middle, new Vector2(fits ? 1 : 0, 1), at - Root.rect.center,
                new Vector2(Width, height));
        }

        public void OnPointerExit(PointerEventData eventData) => Hide();

        private void OnDisable() => Hide();

        private void Hide()
        {
            if (_box) Destroy(_box);
            _box = null;
        }
    }
}
