using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using Lidessa.Api.Data;
using Lidessa.Api.Dtos.Files;
using Microsoft.EntityFrameworkCore;

namespace Lidessa.Api.Services;

public class AvatarService
{
    private static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".gif" };
    private const long MaxFileSizeBytes = 5 * 1024 * 1024;
    private const string CloudinaryFolder = "lidessa/avatars";

    private readonly AppDbContext _db;
    private readonly Cloudinary _cloudinary;

    public AvatarService(AppDbContext db, Cloudinary cloudinary)
    {
        _db = db;
        _cloudinary = cloudinary;
    }

    public async Task<(AvatarUploadResponse? Result, string? Error)> UploadAvatarAsync(long userId, IFormFile? file)
    {
        if (file is null || file.Length == 0)
        {
            return (null, "Debe adjuntar un archivo");
        }

        if (file.Length > MaxFileSizeBytes)
        {
            return (null, "El archivo supera el tamaño máximo permitido (5 MB)");
        }

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(extension) || !file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            return (null, $"Formato no permitido. Use una imagen: {string.Join(", ", AllowedExtensions)}");
        }

        var user = await _db.Users.FindAsync(userId);
        if (user is null)
        {
            return (null, "Usuario no encontrado");
        }

        await using var stream = file.OpenReadStream();
        // Un solo public_id fijo por usuario (en vez de un GUID nuevo cada
        // vez): Cloudinary sobreescribe la imagen anterior sola gracias a
        // Overwrite+Invalidate, así no hace falta borrar nada aparte ni
        // guardar el nombre del archivo viejo para limpiarlo después.
        var uploadParams = new ImageUploadParams
        {
            File = new FileDescription(file.FileName, stream),
            Folder = CloudinaryFolder,
            PublicId = $"user-{userId}",
            Overwrite = true,
            Invalidate = true,
            UseFilename = false,
            UniqueFilename = false,
        };

        var uploadResult = await _cloudinary.UploadAsync(uploadParams);

        if (uploadResult.Error is not null)
        {
            return (null, $"No se pudo subir la imagen: {uploadResult.Error.Message}");
        }

        var avatarUrl = uploadResult.SecureUrl?.ToString() ?? uploadResult.Url?.ToString() ?? "";
        user.AvatarUrl = avatarUrl;
        user.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return (new AvatarUploadResponse { AvatarUrl = avatarUrl }, null);
    }
}
