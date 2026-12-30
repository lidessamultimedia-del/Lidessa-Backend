using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using Lidessa.Api.Dtos.Files;

namespace Lidessa.Api.Services;

// Adjuntos genéricos (material de lección, guía de tarea, imagen de curso/
// blog/servicio, comprobante de pago, etc.): a diferencia de AvatarService no
// queda ligado a ningún usuario/entidad, solo sube el archivo a Cloudinary y
// devuelve su URL para que el caller la persista donde corresponda
// (Lesson.AttachmentUrl, Assignment.AttachmentUrl, Course.ImageUrl, ...).
//
// Antes esto se guardaba en wwwroot/uploads, en el propio disco del
// servidor — en Render (como en casi cualquier PaaS) ese disco es efímero y
// se borra en cada redeploy, así que se perdería todo lo subido. Cloudinary
// guarda el archivo fuera del servidor, en su propio almacenamiento.
public class AttachmentService
{
    private static readonly string[] AllowedExtensions =
    {
        ".pdf", ".doc", ".docx", ".ppt", ".pptx", ".xls", ".xlsx",
        ".jpg", ".jpeg", ".png", ".webp", ".gif",
    };
    private const long MaxFileSizeBytes = 20 * 1024 * 1024;
    private const string CloudinaryFolder = "lidessa/attachments";

    private readonly Cloudinary _cloudinary;

    public AttachmentService(Cloudinary cloudinary)
    {
        _cloudinary = cloudinary;
    }

    public async Task<(AttachmentUploadResponse? Result, string? Error)> UploadAsync(IFormFile? file)
    {
        if (file is null || file.Length == 0)
        {
            return (null, "Debe adjuntar un archivo");
        }

        if (file.Length > MaxFileSizeBytes)
        {
            return (null, $"El archivo supera el tamaño máximo permitido ({MaxFileSizeBytes / 1024 / 1024} MB)");
        }

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(extension))
        {
            return (null, $"Formato no permitido. Use uno de: {string.Join(", ", AllowedExtensions)}");
        }

        await using var stream = file.OpenReadStream();
        var uploadParams = new RawUploadParams
        {
            File = new FileDescription(file.FileName, stream),
            Folder = CloudinaryFolder,
            PublicId = Guid.NewGuid().ToString(),
            UseFilename = false,
            UniqueFilename = false,
        };

        // resourceType "auto": Cloudinary decide si lo trata como imagen (con
        // transformaciones disponibles) o como archivo "raw" (PDF, Word,
        // Excel, PowerPoint) — mismo tipo de archivo mixto que antes aceptaba
        // la carpeta local de adjuntos.
        var uploadResult = await _cloudinary.UploadAsync(uploadParams, "auto");

        if (uploadResult.Error is not null)
        {
            return (null, $"No se pudo subir el archivo: {uploadResult.Error.Message}");
        }

        return (new AttachmentUploadResponse
        {
            FileName = file.FileName,
            Url = uploadResult.SecureUrl?.ToString() ?? uploadResult.Url?.ToString() ?? "",
            SizeBytes = file.Length,
        }, null);
    }
}
