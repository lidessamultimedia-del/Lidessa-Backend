using System.Security.Claims;
using Lidessa.Api.Dtos.Auth;
using Lidessa.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Lidessa.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly AuthService _authService;
    private readonly AccountDeletionService _deletionService;

    public AuthController(AuthService authService, AccountDeletionService deletionService)
    {
        _authService = authService;
        _deletionService = deletionService;
    }

    // Registro público: sin sesión solo se pueden crear cuentas de estudiante
    // (CEET) o de cliente (tienda de Suministros). Profesores y admins solo los puede crear un admin logueado (el token se
    // lee aunque el endpoint no exija [Authorize]). Si no fuera así, cualquiera
    // podría registrarse como admin.
    [HttpPost("register")]
    public async Task<IActionResult> Register(RegisterRequest request)
    {
        var isStaffRole = request.Role is "admin" or "profesor";
        if (isStaffRole && !User.IsInRole("admin"))
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                new { message = "Solo un administrador puede crear cuentas de profesor o administrador" });
        }

        var (user, error) = await _authService.RegisterAsync(request);
        if (error is not null)
        {
            return BadRequest(new { message = error });
        }

        return CreatedAtAction(nameof(Register), new { id = user!.Id }, user);
    }

    // El admin crea cuentas de profesor/estudiante/cliente sin que la persona ponga
    // su propia contraseña — le llega un aviso para activarla.
    [Authorize(Roles = "admin")]
    [HttpPost("invite")]
    public async Task<IActionResult> Invite(InviteAccountRequest request)
    {
        var (user, error) = await _authService.InviteAsync(request);
        if (error is not null)
        {
            return BadRequest(new { message = error });
        }

        return CreatedAtAction(nameof(Invite), new { id = user!.Id }, user);
    }

    [HttpPost("activate-account")]
    public async Task<IActionResult> ActivateAccount(ActivateAccountRequest request)
    {
        var error = await _authService.ActivateAccountAsync(request);
        if (error is not null)
        {
            return BadRequest(new { message = error });
        }

        return NoContent();
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        var (result, error) = await _authService.LoginAsync(request);
        if (error is not null)
        {
            return Unauthorized(new { message = error });
        }

        return Ok(result);
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var userId = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = await _authService.GetMeAsync(userId);
        return user is null ? NotFound() : Ok(user);
    }

    // Guardar cambios en Mi perfil (nombre/correo/teléfono) — cualquier rol
    // autenticado edita su propia cuenta, nunca la de alguien más.
    [Authorize]
    [HttpPut("me")]
    public async Task<IActionResult> UpdateMe(UpdateMeRequest request)
    {
        var userId = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var (user, error) = await _authService.UpdateMeAsync(userId, request);
        if (error is not null)
        {
            return BadRequest(new { message = error });
        }

        return Ok(user);
    }

    // Cambiar la contraseña propia desde Mi perfil, confirmando la actual.
    [Authorize]
    [HttpPost("me/password")]
    public async Task<IActionResult> ChangeMyPassword(ChangePasswordRequest request)
    {
        var userId = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var error = await _authService.ChangePasswordAsync(userId, request);
        return error is null ? NoContent() : BadRequest(new { message = error });
    }

    // Eliminación de cuenta propia — solo estudiante/cliente (admin/profesor
    // las maneja otro admin). El servicio decide si bloquea, anonimiza o
    // borra de verdad según el historial real de la cuenta.
    [Authorize(Roles = "estudiante,cliente")]
    [HttpDelete("me")]
    public async Task<IActionResult> DeleteMe()
    {
        var userId = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var result = await _deletionService.DeleteOwnAccountAsync(userId);
        if (result.Outcome == Dtos.Auth.AccountDeletionOutcomes.Blocked)
        {
            return BadRequest(new { message = result.Reason, outcome = result.Outcome });
        }

        return Ok(result);
    }

    // Cualquier usuario autenticado necesita saber quién es el admin para
    // poder escribirle (ej. un estudiante con una duda general) — GetUsers es
    // admin-only, así que este es el único dato de otra cuenta que puede ver
    // alguien sin ese rol.
    [Authorize]
    [HttpGet("admin-contact")]
    public async Task<IActionResult> GetAdminContact()
    {
        var admin = await _authService.GetAdminContactAsync();
        return admin is null ? NotFound() : Ok(admin);
    }

    // Cuentas reales para que el admin pueda asignar profesores e inscribir
    // estudiantes. ?role=profesor|estudiante|admin filtra.
    [Authorize(Roles = "admin")]
    [HttpGet("users")]
    public async Task<IActionResult> GetUsers([FromQuery] string? role)
    {
        return Ok(await _authService.GetUsersAsync(role));
    }

    // El admin edita el perfil de otra cuenta desde el panel.
    [Authorize(Roles = "admin")]
    [HttpPut("users/{id:long}")]
    public async Task<IActionResult> AdminUpdateUser(long id, AdminUpdateUserRequest request)
    {
        var (user, error) = await _authService.AdminUpdateUserAsync(id, request);
        if (error is not null)
        {
            return BadRequest(new { message = error });
        }

        return Ok(user);
    }

    // El admin corrige el rol principal de una cuenta.
    [Authorize(Roles = "admin")]
    [HttpPut("users/{id:long}/role")]
    public async Task<IActionResult> SetRole(long id, SetRoleRequest request)
    {
        var (user, error) = await _authService.SetRoleAsync(id, request.Role);
        if (error is not null)
        {
            return BadRequest(new { message = error });
        }

        return Ok(user);
    }

    // El admin elimina cualquier cuenta (profesor/estudiante/cliente) desde
    // Usuarios y Roles / Profesores / Estudiantes.
    [Authorize(Roles = "admin")]
    [HttpDelete("users/{id:long}")]
    public async Task<IActionResult> DeleteAccount(long id)
    {
        var result = await _deletionService.DeleteAccountAsAdminAsync(id);
        if (result.Outcome == Dtos.Auth.AccountDeletionOutcomes.Blocked)
        {
            return BadRequest(new { message = result.Reason, outcome = result.Outcome });
        }

        return Ok(result);
    }

    // El admin activa/desactiva cualquier cuenta — una desactivada no puede
    // iniciar sesión (sigue existiendo con su historial intacto).
    [Authorize(Roles = "admin")]
    [HttpPut("users/{id:long}/active")]
    public async Task<IActionResult> SetActive(long id, SetActiveRequest request)
    {
        var (user, error) = await _authService.SetActiveAsync(id, request.Active);
        if (error is not null)
        {
            return BadRequest(new { message = error });
        }

        return Ok(user);
    }

    // Cuentas vinculadas (ver 2.2): agrega un rol a una cuenta existente
    // (profesor/estudiante/cliente) y le avisa al dueño. Body: { "role": "cliente" }.
    [Authorize(Roles = "admin")]
    [HttpPost("users/{id:long}/roles")]
    public async Task<IActionResult> AddRole(long id, AddRoleRequest request)
    {
        var adminId = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var (user, error, notFound) = await _authService.AddRoleAsync(id, request, adminId);
        if (notFound)
        {
            return NotFound(new { message = "Cuenta no encontrada" });
        }

        if (error is not null)
        {
            return BadRequest(new { message = error });
        }

        return Ok(user);
    }

    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh(RefreshTokenRequest request)
    {
        var (result, error) = await _authService.RefreshAsync(request);
        if (error is not null)
        {
            return Unauthorized(new { message = error });
        }

        return Ok(result);
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout(RefreshTokenRequest request)
    {
        await _authService.LogoutAsync(request);
        return NoContent();
    }

    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request)
    {
        await _authService.ForgotPasswordAsync(request);
        // Respuesta genérica siempre, exista o no la cuenta, para no filtrar
        // qué correos están registrados. El código ya no se expone aquí —
        // se lo manda Resend por correo real a quien tenga la cuenta.
        return Ok(new
        {
            message = "Si el correo existe, se generó un código de recuperación",
        });
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request)
    {
        var error = await _authService.ResetPasswordAsync(request);
        if (error is not null)
        {
            return BadRequest(new { message = error });
        }

        return NoContent();
    }
}
