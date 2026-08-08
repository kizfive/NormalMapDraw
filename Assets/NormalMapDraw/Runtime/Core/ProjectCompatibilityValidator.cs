using System;
using System.Collections.Generic;

namespace NormalMapDraw.Core
{
    public static class ProjectCompatibilityValidator
    {
        public static IReadOnlyList<string> Validate(PaintProjectV1 project, PmxAsset asset)
        {
            if (project == null) throw new ArgumentNullException(nameof(project));
            if (asset == null) throw new ArgumentNullException(nameof(asset));
            var errors = new List<string>();
            if (!string.IsNullOrWhiteSpace(project.sourcePmxSha256)
                && !string.Equals(project.sourcePmxSha256, asset.SourceSha256, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("The PMX SHA-256 does not match the model recorded by this project.");
            }

            var sections = new Dictionary<int, PmxMeshSection>();
            foreach (PmxMeshSection section in asset.MeshSections)
            {
                if (section != null) sections[section.MaterialIndex] = section;
            }
            foreach (MaterialWorkspaceRecord workspace in project.materialWorkspaces)
            {
                if (workspace == null) continue;
                if (!sections.TryGetValue(workspace.materialIndex, out PmxMeshSection section))
                {
                    errors.Add($"Material {workspace.materialIndex} no longer exists in the PMX.");
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(workspace.uvSignature)
                    && !string.Equals(workspace.uvSignature, section.UvSignature, StringComparison.Ordinal))
                {
                    errors.Add($"Material {workspace.materialIndex} UV topology changed; old painting data cannot be applied safely.");
                }
            }
            return errors;
        }

        public static void ThrowIfIncompatible(PaintProjectV1 project, PmxAsset asset)
        {
            IReadOnlyList<string> errors = Validate(project, asset);
            if (errors.Count != 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        }
    }
}
