using System;
using System.Collections.Generic;
using UnityEngine;

namespace NormalMapDraw.Pmx.Textures
{
    /// <summary>
    /// Decodes a detected texture format into a Texture2D. Implementations that
    /// touch Unity objects (for example UnityTextureDecoder) must run on the
    /// Unity main thread.
    /// </summary>
    public interface ITextureDecoder
    {
        IReadOnlyList<TextureFormatKind> SupportedFormats { get; }
        bool CanDecode(TextureFormatKind format);
        Texture2D Decode(byte[] data, TextureDecodeOptions options);
    }

    public interface ITextureDecoderRegistry
    {
        bool TryGetDecoder(TextureFormatKind format, out ITextureDecoder decoder);
        void Register(ITextureDecoder decoder);
    }

    public sealed class TextureDecoderRegistry : ITextureDecoderRegistry
    {
        private readonly Dictionary<TextureFormatKind, ITextureDecoder> _decoders = new Dictionary<TextureFormatKind, ITextureDecoder>();

        public void Register(ITextureDecoder decoder)
        {
            if (decoder == null)
            {
                throw new ArgumentNullException(nameof(decoder));
            }

            foreach (TextureFormatKind format in decoder.SupportedFormats)
            {
                if (format == TextureFormatKind.Unknown)
                {
                    throw new ArgumentException($"Decoder {decoder.GetType().Name} must not declare {TextureFormatKind.Unknown} as a supported format.", nameof(decoder));
                }

                if (!_decoders.TryAdd(format, decoder))
                {
                    throw new InvalidOperationException($"A decoder for {format} is already registered: {_decoders[format].GetType().Name}.");
                }
            }
        }

        public bool TryGetDecoder(TextureFormatKind format, out ITextureDecoder decoder)
        {
            return _decoders.TryGetValue(format, out decoder);
        }
    }
}
