using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using WebExpress.WebCore.WebAsset;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.WebPlugin;

namespace WebExpress.WebCore.WebPackage
{
    /// <summary>
    /// Reads package icons independently of the asset routes that exist while plugins are running.
    /// </summary>
    internal static class PackageIcon
    {
        private const int MaxIconBytes = 128 * 1024;
        private const string AssetMarker = "/assets/";

        /// <summary>
        /// Copies the embedded image declared by a plugin so the catalog can show it after unloading.
        /// </summary>
        /// <param name="plugin">The plugin whose declared icon is read.</param>
        /// <returns>The icon as a data URI, or null if the plugin has no suitable image.</returns>
        internal static string FromPlugin(IPluginContext plugin)
        {
            var assembly = plugin?.Assembly;
            var path = plugin?.Icon?.ToString();
            var marker = path?.IndexOf(AssetMarker, StringComparison.OrdinalIgnoreCase) ?? -1;

            if (assembly is null || marker < 0)
            {
                return null;
            }

            var assemblyName = assembly.GetName().Name;
            var iconId = path[(marker + AssetMarker.Length)..].Replace('/', '.');
            var resource = assembly.GetManifestResourceNames().FirstOrDefault(name =>
                string.Equals(AssetFingerprint.GetId(assemblyName, name)?.Replace('/', '.'), iconId, StringComparison.OrdinalIgnoreCase));

            using var image = resource is not null ? assembly.GetManifestResourceStream(resource) : null;
            return image is not null ? ToDataUri(image, image.Length, resource) : null;
        }

        /// <summary>
        /// Reads an icon supplied in a package manifest, including packages that have never run.
        /// </summary>
        /// <param name="archive">The archive carrying the image.</param>
        /// <param name="path">The archive entry named in its manifest.</param>
        /// <returns>The icon as a data URI, or null if the archive has no suitable image.</returns>
        internal static string FromArchive(ZipArchive archive, string path)
        {
            var entry = string.IsNullOrWhiteSpace(path) ? null : archive.GetEntry(path.Replace('\\', '/'));
            if (entry is null || entry.Length is <= 0 or > MaxIconBytes)
            {
                return null;
            }

            try
            {
                using var image = entry.Open();
                return ToDataUri(image, entry.Length, entry.Name);
            }
            catch (Exception exception) when (exception is InvalidDataException or EndOfStreamException)
            {
                // a damaged optional image should never prevent the package from loading
                return null;
            }
        }

        /// <summary>
        /// Encodes a small image for use in a catalog row.
        /// </summary>
        /// <param name="source">The stream positioned at the start of the image.</param>
        /// <param name="length">The number of image bytes to read.</param>
        /// <param name="name">The name used to determine the image media type.</param>
        /// <returns>The icon as a data URI, or null if its size or type is unsuitable.</returns>
        private static string ToDataUri(Stream source, long length, string name)
        {
            var mediaType = ContentTypeExtensions.ToContentType(Path.GetExtension(name)).GetMimeType();
            if (length is <= 0 or > MaxIconBytes || !mediaType.StartsWith("image/", StringComparison.Ordinal))
            {
                return null;
            }

            var bytes = new byte[(int)length];
            source.ReadExactly(bytes);
            return $"data:{mediaType};base64,{Convert.ToBase64String(bytes)}";
        }
    }
}
