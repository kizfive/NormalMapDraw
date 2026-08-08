using System;
using System.Collections.Generic;

namespace NormalMapDraw.Core
{
    public static class ProjectSchemaValidator
    {
        public static IReadOnlyList<string> Validate(PaintProjectV1 project)
        {
            var errors = new List<string>();
            if (project == null)
            {
                errors.Add("Project is null.");
                return errors;
            }

            if (project.schemaVersion != ProjectSchema.CurrentVersion)
            {
                errors.Add($"Unsupported schema version {project.schemaVersion}.");
            }

            if (string.IsNullOrWhiteSpace(project.projectId))
            {
                errors.Add("Project ID is missing.");
            }

            var materialIndices = new HashSet<int>();
            var workspaceIds = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < project.materialWorkspaces.Count; index++)
            {
                var workspace = project.materialWorkspaces[index];
                var prefix = $"materialWorkspaces[{index}]";
                if (workspace == null)
                {
                    errors.Add($"{prefix} is null.");
                    continue;
                }

                if (!materialIndices.Add(workspace.materialIndex))
                {
                    errors.Add($"Duplicate material workspace for index {workspace.materialIndex}.");
                }

                if (string.IsNullOrWhiteSpace(workspace.workspaceId) || !workspaceIds.Add(workspace.workspaceId))
                {
                    errors.Add($"{prefix} has a missing or duplicate workspace ID.");
                }

                ValidateDimension(workspace.canvasWidth, $"{prefix}.canvasWidth", errors);
                ValidateDimension(workspace.canvasHeight, $"{prefix}.canvasHeight", errors);

                if (workspace.layers.Count > ProjectSchema.MaxLayersPerMaterial)
                {
                    errors.Add(
                        $"{prefix} has {workspace.layers.Count} layers; maximum is {ProjectSchema.MaxLayersPerMaterial}.");
                }

                var layerIds = new HashSet<string>(StringComparer.Ordinal);
                for (var layerIndex = 0; layerIndex < workspace.layers.Count; layerIndex++)
                {
                    var layer = workspace.layers[layerIndex];
                    if (layer == null)
                    {
                        errors.Add($"{prefix}.layers[{layerIndex}] is null.");
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(layer.layerId) || !layerIds.Add(layer.layerId))
                    {
                        errors.Add($"{prefix}.layers[{layerIndex}] has a missing or duplicate layer ID.");
                    }

                    if (layer.opacity < 0f || layer.opacity > 1f)
                    {
                        errors.Add($"{prefix}.layers[{layerIndex}].opacity must be between 0 and 1.");
                    }
                }
            }

            if (project.activeMaterialIndex >= 0 && !materialIndices.Contains(project.activeMaterialIndex))
            {
                errors.Add("Active material does not have a workspace.");
            }

            return errors;
        }

        public static void ThrowIfInvalid(PaintProjectV1 project)
        {
            var errors = Validate(project);
            if (errors.Count > 0)
            {
                throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
            }
        }

        private static void ValidateDimension(int value, string field, ICollection<string> errors)
        {
            if (value <= 0 || value > ProjectSchema.MaxCanvasDimension)
            {
                errors.Add($"{field} must be between 1 and {ProjectSchema.MaxCanvasDimension}.");
            }
        }
    }
}

