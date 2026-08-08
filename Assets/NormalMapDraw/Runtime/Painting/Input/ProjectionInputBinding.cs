using System;
using System.Collections.Generic;
using System.Threading;
using NormalMapDraw.Core;
using NormalMapDraw.Painting.Projection;
using UnityEngine;

namespace NormalMapDraw.Painting.Input
{
    public sealed class ProjectionInputBinding : IDisposable
    {
        private readonly PaintingInputRouter _input;
        private readonly ProjectionPainter _painter;
        private readonly IMaterialWorkspaceManager _workspaces;
        private bool _stroke;

        public ProjectionInputBinding(
            PaintingInputRouter input,
            ProjectionPainter painter,
            IMaterialWorkspaceManager workspaces)
        {
            _input = input ?? throw new ArgumentNullException(nameof(input));
            _painter = painter ?? throw new ArgumentNullException(nameof(painter));
            _workspaces = workspaces ?? throw new ArgumentNullException(nameof(workspaces));
            input.StrokeStarted += OnStrokeStarted;
            input.StrokeSamples += OnStrokeSamples;
            input.StrokeEnded += OnStrokeEnded;
            input.PenTailEraserChanged += painter.SetPenTailEraserOverride;
            input.SideButtonInvertChanged += painter.SetSideButtonInvertOverride;
        }

        private void OnStrokeStarted()
        {
            if (!_painter.CanPaint) return;
            try
            {
                _painter.BeginStroke(_workspaces.GetRecord(_workspaces.ActiveMaterialIndex).brush);
                _stroke = true;
            }
            catch (Exception error) { Debug.LogException(error); }
        }

        private void OnStrokeSamples(IReadOnlyList<BrushSample> samples)
        {
            if (!_stroke || samples == null || samples.Count == 0) return;
            try
            {
                var copy = new BrushSample[samples.Count];
                for (int index = 0; index < copy.Length; index++) copy[index] = samples[index];
                _painter.AddSamples(copy);
                _painter.FlushPendingAsync(CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (Exception error)
            {
                _painter.CancelStroke(); _stroke = false; Debug.LogException(error);
            }
        }

        private async void OnStrokeEnded()
        {
            if (!_stroke) return;
            _stroke = false;
            try { await _painter.EndStrokeAsync(CancellationToken.None); }
            catch (Exception error) { Debug.LogException(error); }
        }

        public void Dispose()
        {
            _input.StrokeStarted -= OnStrokeStarted;
            _input.StrokeSamples -= OnStrokeSamples;
            _input.StrokeEnded -= OnStrokeEnded;
            _input.PenTailEraserChanged -= _painter.SetPenTailEraserOverride;
            _input.SideButtonInvertChanged -= _painter.SetSideButtonInvertOverride;
            if (_stroke) _painter.CancelStroke();
            _painter.Dispose();
        }
    }
}
