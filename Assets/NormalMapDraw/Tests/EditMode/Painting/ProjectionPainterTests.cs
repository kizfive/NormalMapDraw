using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using NormalMapDraw.Core;
using NormalMapDraw.Painting;
using NormalMapDraw.Painting.Projection;
using UnityEngine;

namespace NormalMapDraw.Tests.Painting
{
    public sealed class ProjectionPainterTests
    {
        [Test]
        public async Task BatchesSamplesAndMapsPressureIndependently()
        {
            var project = new PaintProjectV1();
            using var workspaces = new MaterialWorkspaceManager(project);
            await workspaces.CreateAsync(4, 1024, 1024, CancellationToken.None);
            var backend = new RecordingBackend();
            using var painter = new ProjectionPainter(backend, workspaces, maxSamplesPerBatch: 2, ownsBackend: false);
            var brush = new BrushSettingsRecord
            {
                pressureAffectsSize = true,
                pressureAffectsStrength = false,
                pressureGamma = 2f,
                mirrorLocalX = true,
                sizePixels = 10f,
                spacing = 1f,
            };

            painter.BeginStroke(brush);
            painter.AddSamples(new[]
            {
                new BrushSample(new Vector2(0f, 0f), 0.5f, 0),
                new BrushSample(new Vector2(10f, 0f), 1f, 1),
                new BrushSample(new Vector2(20f, 0f), 0.25f, 2),
            });
            await painter.EndStrokeAsync(CancellationToken.None);

            Assert.That(backend.Batches.Count, Is.EqualTo(2));
            Assert.That(backend.Batches[0].Samples[0].SizeScale, Is.EqualTo(0.25f).Within(0.0001f));
            Assert.That(backend.Batches[0].Samples[0].StrengthScale, Is.EqualTo(1f));
            Assert.That(backend.Batches[0].MirrorLocalX, Is.True);
            Assert.That(painter.State, Is.EqualTo(ProjectionPainterState.Idle));
        }

        [Test]
        public async Task BackendFailureCancelsAndReturnsPainterToIdle()
        {
            var project = new PaintProjectV1();
            using var workspaces = new MaterialWorkspaceManager(project);
            await workspaces.CreateAsync(1, 1024, 1024, CancellationToken.None);
            var backend = new RecordingBackend { ThrowOnEnd = true };
            using var painter = new ProjectionPainter(backend, workspaces, ownsBackend: false);
            painter.BeginStroke(new BrushSettingsRecord());

            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await painter.EndStrokeAsync(CancellationToken.None));

            Assert.That(backend.CancelCount, Is.EqualTo(1));
            Assert.That(painter.State, Is.EqualTo(ProjectionPainterState.Idle));
        }

        private sealed class RecordingBackend : IProjectionDispatchBackend
        {
            public List<ProjectionStrokeBatch> Batches { get; } = new();
            public bool ThrowOnEnd { get; set; }
            public int CancelCount { get; private set; }
            public void BeginStroke(in ProjectionStrokeDescriptor descriptor) { }
            public void UploadBatch(in ProjectionStrokeBatch batch) => Batches.Add(batch);
            public void EndStroke()
            {
                if (ThrowOnEnd) throw new InvalidOperationException("fixture");
            }
            public void CancelStroke() => CancelCount++;
            public void Dispose() { }
        }
    }
}
