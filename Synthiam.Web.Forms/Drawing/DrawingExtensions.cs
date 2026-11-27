// =============================================================================
// Synthiam.Web.Forms - Drawing Extension Methods
// Web-specific helper methods for System.Drawing types (ToCss, ToDataUri).
// =============================================================================

using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;

namespace Synthiam.Web.Forms {

  /// <summary>
  /// Extension methods that add web-specific functionality (CSS, data URIs)
  /// to real System.Drawing types.
  /// </summary>
  public static class DrawingExtensions {

    // ──────────────────────────────────────────────
    // Color extensions
    // ──────────────────────────────────────────────

    /// <summary>
    /// Returns a CSS color string: rgb(r,g,b) or rgba(r,g,b,a).
    /// </summary>
    public static string ToCss(this Color c) {
      if (c.A == 255)
        return string.Format("rgb({0},{1},{2})", c.R, c.G, c.B);
      double alpha = Math.Round(c.A / 255.0, 3);
      return string.Format("rgba({0},{1},{2},{3})", c.R, c.G, c.B, alpha);
    }

    // ──────────────────────────────────────────────
    // Font extensions
    // ──────────────────────────────────────────────

    /// <summary>
    /// Returns a CSS font shorthand string, e.g. "italic bold 12pt 'Segoe UI'".
    /// Appends text-decoration if Underline or Strikeout is set.
    /// </summary>
    public static string ToCss(this Font font) {
      string style = "";
      if (font.Italic) style += "italic ";
      if (font.Bold) style += "bold ";

      float sizePt = font.SizeInPoints;
      string sizeStr = sizePt.ToString("0.##") + "pt";

      string css = string.Format("{0}{1} {2}", style, sizeStr, "'" + font.Name + "'");

      string extra = "";
      if (font.Underline && font.Strikeout) extra = "text-decoration:underline line-through";
      else if (font.Underline) extra = "text-decoration:underline";
      else if (font.Strikeout) extra = "text-decoration:line-through";

      if (extra.Length > 0) css += ";" + extra;

      return css;
    }

    // ──────────────────────────────────────────────
    // Image extensions
    // ──────────────────────────────────────────────

    private const string EMPTY_DATA_URI = "data:image/png;base64,";

    /// <summary>
    /// When true, large images without alpha (camera frames, photos) are sent
    /// as JPEG instead of PNG: many times faster to encode and smaller on the wire.
    /// </summary>
    public static bool PreferJpegForLargeOpaqueImages = true;

    /// <summary>Pixel area at or above which an opaque image counts as "large".</summary>
    public static int JpegAreaThreshold = 128 * 128;

    /// <summary>JPEG quality (1-100) used for large opaque images.</summary>
    public static long JpegQuality = 85;

    private sealed class DataUriEntry {

      public string Uri;
    }

    /// <summary>
    /// Encoded data URI per Image instance. Weak keys: entries die with the image.
    /// Encoding (PNG/JPEG + base64) is by far the most expensive part of a render,
    /// so it happens once per image instead of on every render.
    /// </summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Image, DataUriEntry> _dataUriCache =
      new System.Runtime.CompilerServices.ConditionalWeakTable<Image, DataUriEntry>();

    private static ImageCodecInfo _jpegCodec;
    private static bool _jpegCodecResolved;

    /// <summary>
    /// Returns a data URI string (data:mime;base64,...) for the image.
    /// The result is cached per Image instance; call InvalidateDataUri (or
    /// Control.Invalidate / Refresh, or re-assign PictureBox.Image) after drawing
    /// on an image in place.
    /// </summary>
    public static string ToDataUri(this Image image) {

      if (image == null)
        return EMPTY_DATA_URI;

      if (_dataUriCache.TryGetValue(image, out var entry))
        return entry.Uri;

      var uri = encodeDataUri(image);

      _dataUriCache.AddOrUpdate(image, new DataUriEntry { Uri = uri });

      return uri;
    }

    /// <summary>
    /// Drops the cached data URI for an image whose pixels were modified in place.
    /// </summary>
    public static void InvalidateDataUri(this Image image) {

      if (image != null)
        _dataUriCache.Remove(image);
    }

    private static string encodeDataUri(Image image) {

      try {

        // GDI+ images are not thread-safe; serialize access while encoding
        lock (image) {

          var raw = image.RawFormat.Guid;
          ImageFormat format;
          string mimeType;
          bool useJpegQuality = false;

          // Pick a format that has an encoder up front - no exception-driven fallback
          if (raw == ImageFormat.Jpeg.Guid) {

            format = ImageFormat.Jpeg;
            mimeType = "image/jpeg";
          } else if (raw == ImageFormat.Gif.Guid) {

            format = ImageFormat.Gif;
            mimeType = "image/gif";
          } else if (raw == ImageFormat.Png.Guid) {

            format = ImageFormat.Png;
            mimeType = "image/png";
          } else if (isLargeOpaque(image)) {

            // MemoryBmp / Bmp camera frames & photos
            format = ImageFormat.Jpeg;
            mimeType = "image/jpeg";
            useJpegQuality = true;
          } else {

            // MemoryBmp, Bmp, Icon, Tiff, Emf ... -> PNG (always encodable, keeps alpha)
            format = ImageFormat.Png;
            mimeType = "image/png";
          }

          using (var ms = new MemoryStream(4096)) {

            var codec = useJpegQuality ? getJpegCodec() : null;

            if (codec != null) {

              using (var parameters = new EncoderParameters(1)) {

                parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, JpegQuality);
                image.Save(ms, codec, parameters);
              }
            } else {

              image.Save(ms, format);
            }

            if (ms.Length == 0)
              return EMPTY_DATA_URI;

            // Encode straight from the stream buffer (no ToArray copy)
            return string.Concat("data:", mimeType, ";base64,", Convert.ToBase64String(ms.GetBuffer(), 0, (int)ms.Length));
          }
        }
      } catch {

        // Disposed or otherwise unreadable image
        return EMPTY_DATA_URI;
      }
    }

    private static bool isLargeOpaque(Image image) {

      if (!PreferJpegForLargeOpaqueImages)
        return false;

      var pf = image.PixelFormat;

      // Indexed and alpha formats stay PNG (palette / transparency would be lost)
      if (Image.IsAlphaPixelFormat(pf) || (pf & PixelFormat.Indexed) != 0)
        return false;

      return (long)image.Width * image.Height >= JpegAreaThreshold;
    }

    private static ImageCodecInfo getJpegCodec() {

      if (!_jpegCodecResolved) {

        foreach (var codec in ImageCodecInfo.GetImageEncoders()) {

          if (codec.FormatID == ImageFormat.Jpeg.Guid) {

            _jpegCodec = codec;
            break;
          }
        }

        _jpegCodecResolved = true;
      }

      return _jpegCodec;
    }

    private static string GetMimeType(ImageFormat format) {
      if (format == null) return "image/png";
      if (format.Guid == ImageFormat.Jpeg.Guid) return "image/jpeg";
      if (format.Guid == ImageFormat.Gif.Guid) return "image/gif";
      if (format.Guid == ImageFormat.Bmp.Guid) return "image/bmp";
      if (format.Guid == ImageFormat.Tiff.Guid) return "image/tiff";
      if (format.Guid == ImageFormat.Icon.Guid) return "image/x-icon";
      return "image/png";
    }
  }
}
