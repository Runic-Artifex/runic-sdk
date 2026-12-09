using System.IO;
using System.Reflection;
using Microsoft.AspNetCore.Http;
using RunicArtifex.Assets;
using RunicArtifex.Assets.AspNetCore;
using RunicArtifex.Assets.Desktop;

var source = AssetArchive.ReadEmbedded(Assembly.GetExecutingAssembly());

await source.ValidateAsync();
AssetDescriptor entry = source.Manifest.EntryPoint;
var aspNetResponse = new DefaultHttpContext();
aspNetResponse.Response.Body = new MemoryStream();
aspNetResponse.Request.Headers.Range = "bytes=0-0";
await RaxAssetEndpointExtensions.WriteAssetAsync(aspNetResponse, source, entry);
global::RunicArtifex.Desktop.ContentHandler desktopHandler = source.ToDesktopContentHandler();
return desktopHandler is not null
    && aspNetResponse.Response.StatusCode == StatusCodes.Status206PartialContent
    && aspNetResponse.Response.Headers.ContentRange == "bytes 0-0/" + entry.Length
    && aspNetResponse.Response.Body.Length == 1
    ? 0
    : 1;
