using System.Security.Cryptography;
using Lidessa.Api.Data;
using Lidessa.Api.Dtos.Auth;
using Lidessa.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Lidessa.Api.Services;

// Eliminación de cuenta propia (self-service), solo para estudiante/cliente
// — admin y profesor siempre los maneja otro admin. Si la cuenta tiene más
// de un rol vinculado (ver 2.2) se bloquea: mezclar ese caso con las reglas
// de abajo es demasiado riesgoso para un primer corte, mejor que lo haga un
// admin a mano.
//
// Reglas (estudiante): se bloquea si tiene algún curso inscrito sin terminar
// (usa el mismo cálculo de avance que el LMS, LessonProgressService). Si no
// hay nada bloqueando pero sí hay historial real (inscripciones, tareas,
// exámenes, certificados, mensajes, PQRSF), se anonimiza en vez de borrar —
// esas filas tienen relaciones "Restrict" a propósito para no perder
// historial académico. Si nunca hubo nada de eso, se borra de verdad.
//
// Reglas (cliente): se bloquea si tiene un pedido en un estado abierto
// (pending/confirmed/shipped). Si no, y tiene pedidos cerrados o tickets
// PQRSF, se anonimiza (el pedido ya queda con ClientId en NULL por su
// cuenta, pero se anonimiza para no dejar nombre/correo real colgado del
// historial de ventas mientras tanto). Si nunca pidió nada, se borra.
public class AccountDeletionService
{
    private readonly AppDbContext _db;
    private readonly LessonProgressService _progress;

    public AccountDeletionService(AppDbContext db, LessonProgressService progress)
    {
        _db = db;
        _progress = progress;
    }

    public async Task<DeleteAccountResponse> DeleteOwnAccountAsync(long userId)
    {
        var user = await _db.Users.Include(u => u.Roles).SingleAsync(u => u.Id == userId);

        // Roles trae también una fila para el rol principal (ver ToResponse),
        // así que "vinculado" es cualquier fila con un rol DISTINTO al
        // principal, no el solo hecho de tener alguna fila.
        if (user.Roles.Any(r => r.Role != user.Role))
        {
            return Blocked("Su cuenta tiene más de un rol vinculado. Pida a un administrador que la elimine.");
        }

        return user.Role switch
        {
            "estudiante" => await DeleteStudentAsync(user),
            "cliente" => await DeleteClientAsync(user),
            _ => Blocked("Este tipo de cuenta no se puede eliminar desde aquí. Pida a un administrador que la elimine."),
        };
    }

    // El admin elimina cualquier cuenta (profesor/estudiante/cliente, nunca
    // admin) desde Usuarios y Roles / Profesores / Estudiantes — a
    // diferencia de la propia, acá no importa si tiene un rol vinculado
    // (es el admin decidiendo, no la persona misma sobre su única cuenta).
    public async Task<DeleteAccountResponse> DeleteAccountAsAdminAsync(long targetUserId)
    {
        var user = await _db.Users.SingleOrDefaultAsync(u => u.Id == targetUserId);
        if (user is null) return Blocked("Usuario no encontrado");
        if (user.Role == "admin") return Blocked("No se puede eliminar una cuenta de administrador");

        return user.Role switch
        {
            "estudiante" => await DeleteStudentAsync(user),
            "cliente" => await DeleteClientAsync(user),
            "profesor" => await DeleteTeacherAsync(user),
            _ => Blocked("Este tipo de cuenta no se puede eliminar"),
        };
    }

    private async Task<DeleteAccountResponse> DeleteTeacherAsync(AppUser user)
    {
        var hasHistory = await _db.Courses.AnyAsync(c => c.TeacherId == user.Id)
            || await _db.Messages.AnyAsync(m => m.FromUserId == user.Id || m.ToUserId == user.Id)
            || await _db.BlogPosts.AnyAsync(b => b.CreatedByUserId == user.Id)
            || await _db.PqrsfTickets.AnyAsync(t => t.AccountId == user.Id);

        return hasHistory ? await AnonymizeAsync(user) : await HardDeleteAsync(user);
    }

    private async Task<DeleteAccountResponse> DeleteStudentAsync(AppUser user)
    {
        var enrolledCourseIds = await _db.CourseEnrollments
            .Where(e => e.StudentId == user.Id)
            .Select(e => e.CourseId)
            .ToListAsync();

        foreach (var courseId in enrolledCourseIds)
        {
            var progress = await _progress.GetProgressAsync(courseId, user.Id);
            if (progress.AvancePercent < 100)
            {
                return Blocked("Tiene un curso en curso sin terminar. Complételo o pida a un administrador que lo retire primero.");
            }
        }

        var hasHistory = enrolledCourseIds.Count > 0
            || await _db.Submissions.AnyAsync(s => s.StudentId == user.Id)
            || await _db.QuizAttempts.AnyAsync(a => a.StudentId == user.Id)
            || await _db.LessonProgress.AnyAsync(p => p.StudentId == user.Id)
            || await _db.Certifications.AnyAsync(c => c.StudentId == user.Id)
            || await _db.Messages.AnyAsync(m => m.FromUserId == user.Id || m.ToUserId == user.Id)
            || await _db.PqrsfTickets.AnyAsync(t => t.AccountId == user.Id);

        return hasHistory ? await AnonymizeAsync(user) : await HardDeleteAsync(user);
    }

    private async Task<DeleteAccountResponse> DeleteClientAsync(AppUser user)
    {
        var hasOpenOrder = await _db.SupplyOrders.AnyAsync(o =>
            o.ClientId == user.Id && Models.SupplyOrderStatuses.HoldingStock.Contains(o.Status));
        if (hasOpenOrder)
        {
            return Blocked("Tiene un pedido en curso. Espere a que se complete o lo rechacen antes de eliminar su cuenta.");
        }

        var hasHistory = await _db.SupplyOrders.AnyAsync(o => o.ClientId == user.Id)
            || await _db.PqrsfTickets.AnyAsync(t => t.AccountId == user.Id);

        return hasHistory ? await AnonymizeAsync(user) : await HardDeleteAsync(user);
    }

    private async Task<DeleteAccountResponse> AnonymizeAsync(AppUser user)
    {
        user.Name = "Cuenta eliminada";
        user.Email = $"eliminado-{user.Id}@lidessa.local";
        user.Phone = string.Empty;
        user.DocumentNumber = null;
        user.Address = null;
        user.AvatarUrl = null;
        // Hash aleatorio e inútil (no vacío): nadie puede loguearse con esto,
        // pero BCrypt.Verify necesita un hash con formato válido o lanza una
        // excepción en vez de simplemente devolver false.
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        user.Active = false;
        user.UpdatedAt = DateTime.UtcNow;

        _db.UserSessions.RemoveRange(_db.UserSessions.Where(s => s.UserId == user.Id));
        _db.PasswordResetCodes.RemoveRange(_db.PasswordResetCodes.Where(c => c.UserId == user.Id));
        _db.AccountInviteTokens.RemoveRange(_db.AccountInviteTokens.Where(t => t.UserId == user.Id));

        await _db.SaveChangesAsync();
        return new DeleteAccountResponse { Outcome = AccountDeletionOutcomes.Anonymized };
    }

    private async Task<DeleteAccountResponse> HardDeleteAsync(AppUser user)
    {
        _db.Users.Remove(user);
        await _db.SaveChangesAsync();
        return new DeleteAccountResponse { Outcome = AccountDeletionOutcomes.Deleted };
    }

    private static DeleteAccountResponse Blocked(string reason) =>
        new() { Outcome = AccountDeletionOutcomes.Blocked, Reason = reason };
}
