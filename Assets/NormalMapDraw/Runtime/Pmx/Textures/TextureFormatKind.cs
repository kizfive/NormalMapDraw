namespace NormalMapDraw.Pmx.Textures
{
    /// <summary>
    /// Image container format identified from file content rather than the file
    /// name extension. PMX sphere (.sph/.spa) files are therefore classified by
    /// the payload they actually contain (typically PNG, TGA, BMP or DDS).
    /// </summary>
    public enum TextureFormatKind
    {
        Unknown = 0,
        Png = 1,
        Jpeg = 2,
        Bmp = 3,
        Tga = 4,
        Dds = 5,
        RadianceHdr = 6,
        OpenExr = 7,
    }
}
