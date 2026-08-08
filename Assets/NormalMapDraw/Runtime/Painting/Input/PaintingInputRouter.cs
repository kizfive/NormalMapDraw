using System;
using System.Collections.Generic;
using NormalMapDraw.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace NormalMapDraw.Painting.Input
{
    public readonly struct ViewGesture
    {
        public ViewGesture(Vector2 rotateDelta, Vector2 panDelta, float zoomDelta)
        {
            RotateDelta = rotateDelta;
            PanDelta = panDelta;
            ZoomDelta = zoomDelta;
        }

        public Vector2 RotateDelta { get; }
        public Vector2 PanDelta { get; }
        public float ZoomDelta { get; }
    }

    /// <summary>
    /// Main-thread Input System adapter for Android pens and touch. Pen input is
    /// always eligible to paint; one-finger painting is opt-in. Navigation uses
    /// one finger to orbit and two fingers to pan/zoom.
    /// </summary>
    public sealed class PaintingInputRouter : MonoBehaviour
    {
        private readonly List<BrushSample> _frameSamples = new(16);
        private bool _penStroke;
        private bool _fingerStroke;
        private int _fingerTouchId = -1;
        private float _previousPinchDistance;

        public bool FingerPaintingEnabled { get; set; }
        public bool InputEnabled { get; set; } = true;

        public event Action StrokeStarted;
        public event Action<IReadOnlyList<BrushSample>> StrokeSamples;
        public event Action StrokeEnded;
        public event Action<bool> PenTailEraserChanged;
        public event Action<bool> SideButtonInvertChanged;
        public event Action<ViewGesture> ViewGestureChanged;

        private void Update()
        {
            if (!InputEnabled)
            {
                EndAllStrokes();
                return;
            }

            bool penOwnsFrame = ProcessPen();
            if (!penOwnsFrame) ProcessTouches();
            else EndFingerStroke();
        }

        private bool ProcessPen()
        {
            Pen pen = Pen.current;
            if (pen == null) return false;

            bool tipDown = pen.tip.isPressed;
            bool eraserDown = pen.eraser != null && pen.eraser.isPressed;
            bool contact = tipDown || eraserDown;
            PenTailEraserChanged?.Invoke(eraserDown);
            SideButtonInvertChanged?.Invoke(pen.firstButton != null && pen.firstButton.isPressed);
            if (contact && !_penStroke)
            {
                _penStroke = true;
                StrokeStarted?.Invoke();
            }

            if (contact)
            {
                float pressure = pen.pressure != null ? pen.pressure.ReadValue() : 1f;
                if (float.IsNaN(pressure) || float.IsInfinity(pressure) || pressure <= 0f) pressure = 1f;
                EmitSample(pen.position.ReadValue(), pressure);
            }
            else if (_penStroke)
            {
                _penStroke = false;
                StrokeEnded?.Invoke();
            }

            return contact || _penStroke;
        }

        private void ProcessTouches()
        {
            Touchscreen touchscreen = Touchscreen.current;
            if (touchscreen == null)
            {
                EndFingerStroke();
                return;
            }

            TouchControl first = null;
            TouchControl second = null;
            for (int index = 0; index < touchscreen.touches.Count; index++)
            {
                TouchControl touch = touchscreen.touches[index];
                if (!touch.press.isPressed) continue;
                if (first == null) first = touch;
                else
                {
                    second = touch;
                    break;
                }
            }

            if (first == null)
            {
                EndFingerStroke();
                _previousPinchDistance = 0f;
                return;
            }

            if (second != null)
            {
                EndFingerStroke();
                Vector2 firstPosition = first.position.ReadValue();
                Vector2 secondPosition = second.position.ReadValue();
                Vector2 pan = (first.delta.ReadValue() + second.delta.ReadValue()) * 0.5f;
                float distance = Vector2.Distance(firstPosition, secondPosition);
                float zoom = _previousPinchDistance > 0f ? distance - _previousPinchDistance : 0f;
                _previousPinchDistance = distance;
                ViewGestureChanged?.Invoke(new ViewGesture(Vector2.zero, pan, zoom));
                return;
            }

            _previousPinchDistance = 0f;
            if (!FingerPaintingEnabled)
            {
                EndFingerStroke();
                ViewGestureChanged?.Invoke(new ViewGesture(first.delta.ReadValue(), Vector2.zero, 0f));
                return;
            }

            int touchId = first.touchId.ReadValue();
            if (!_fingerStroke || _fingerTouchId != touchId)
            {
                EndFingerStroke();
                _fingerStroke = true;
                _fingerTouchId = touchId;
                StrokeStarted?.Invoke();
            }

            EmitSample(first.position.ReadValue(), 1f);
        }

        private void EmitSample(Vector2 position, float pressure)
        {
            _frameSamples.Clear();
            _frameSamples.Add(new BrushSample(position, pressure, Time.unscaledTimeAsDouble));
            StrokeSamples?.Invoke(_frameSamples);
        }

        private void EndFingerStroke()
        {
            if (!_fingerStroke) return;
            _fingerStroke = false;
            _fingerTouchId = -1;
            StrokeEnded?.Invoke();
        }

        private void EndAllStrokes()
        {
            if (_penStroke)
            {
                _penStroke = false;
                StrokeEnded?.Invoke();
            }

            EndFingerStroke();
            PenTailEraserChanged?.Invoke(false);
            SideButtonInvertChanged?.Invoke(false);
        }

        private void OnDisable()
        {
            EndAllStrokes();
        }
    }
}
