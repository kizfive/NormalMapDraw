using System;
using System.Collections.Generic;
using NormalMapDraw.Core;

namespace NormalMapDraw.Projects.Repository
{
    /// <summary>
    /// Collects every binary entry referenced by a project document. Same-name
    /// references are deduplicated; names that collide only in case are rejected
    /// so the archive stays portable to case-insensitive file systems.
    /// </summary>
    internal static class ProjectEntryCollector
    {
        public static List<string> Collect(PaintProjectV1 project, int maxEntryNameLength)
        {
            var entries = new List<string>();
            var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int workspaceIndex = 0; workspaceIndex < project.materialWorkspaces.Count; workspaceIndex++)
            {
                MaterialWorkspaceRecord workspace = project.materialWorkspaces[workspaceIndex];
                if (workspace == null)
                {
                    continue;
                }

                string prefix = "materialWorkspaces[" + workspaceIndex + "]";
                AddReference(entries, seen, workspace.baseNormalEntry, prefix + ".baseNormalEntry", maxEntryNameLength);
                AddReference(entries, seen, workspace.thumbnailEntry, prefix + ".thumbnailEntry", maxEntryNameLength);
                if (workspace.brush != null)
                {
                    AddReference(entries, seen, workspace.brush.customTipEntry, prefix + ".brush.customTipEntry", maxEntryNameLength);
                }

                for (int layerIndex = 0; layerIndex < workspace.layers.Count; layerIndex++)
                {
                    HeightLayerRecord layer = workspace.layers[layerIndex];
                    if (layer == null)
                    {
                        continue;
                    }

                    AddReference(
                        entries,
                        seen,
                        layer.dataEntry,
                        prefix + ".layers[" + layerIndex + "].dataEntry",
                        maxEntryNameLength);
                }
            }

            if (project.globalPreview != null && !string.IsNullOrWhiteSpace(project.globalPreview.hdriEntryOrUri))
            {
                string hdri = project.globalPreview.hdriEntryOrUri;
                if (!ProjectEntryPath.IsExternalUri(hdri))
                {
                    AddReference(entries, seen, hdri, "globalPreview.hdriEntryOrUri", maxEntryNameLength);
                }
            }

            return entries;
        }

        private static void AddReference(
            List<string> entries,
            Dictionary<string, string> seen,
            string name,
            string fieldName,
            int maxLength)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            ProjectEntryPath.ThrowIfInvalidEntryName(name, maxLength, fieldName);
            if (string.Equals(name, NmdProjectFormat.ManifestEntryName, StringComparison.OrdinalIgnoreCase))
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.ReservedEntry,
                    fieldName + " may not use the reserved entry name '" + NmdProjectFormat.ManifestEntryName + "'.");
            }

            if (seen.TryGetValue(name, out string existing))
            {
                if (string.Equals(existing, name, StringComparison.Ordinal))
                {
                    return;
                }

                throw new ProjectRepositoryException(
                    ProjectRepositoryError.DuplicateEntry,
                    "Entries '" + existing + "' and '" + name + "' collide case-insensitively.");
            }

            seen.Add(name, name);
            entries.Add(name);
        }
    }
}
