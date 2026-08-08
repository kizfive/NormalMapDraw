namespace NormalMapDraw.Core
{
    public enum NormalConvention
    {
        OpenGlPositiveY = 0,
        DirectXNegativeY = 1,
    }

    public enum BrushTool
    {
        Raise = 0,
        Lower = 1,
        Blur = 2,
        Erase = 3,
        Stamp = 4,
    }

    public enum PreviewMode
    {
        PbrFinal = 0,
        UnlitMaterial = 1,
        LitClay = 2,
        NormalRgb = 3,
        HeightGrayscale = 4,
        UvWireframe = 5,
    }

    public enum SphereTextureMode
    {
        Disabled = 0,
        Multiply = 1,
        Add = 2,
        SubTexture = 3,
    }

    public enum PmxSkinningType
    {
        Bdef1 = 0,
        Bdef2 = 1,
        Bdef4 = 2,
        Sdef = 3,
        Qdef = 4,
    }

    public enum WorkspaceLoadState
    {
        Unloaded = 0,
        Loading = 1,
        Ready = 2,
        Saving = 3,
        Failed = 4,
    }
}

