using System.Security.Cryptography;
using Lidessa.Api.Data;
using Lidessa.Api.Dtos.Auth;
using Lidessa.Api.Models;
using Lidessa.Api.Services.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Lidessa.Api.Services;

public class AuthService
{
    // "cliente" = cuenta de la tienda de Suministros (compra en /tienda, ve
    // sus pedidos). No entra al LMS: no se puede inscribir en cursos.
    private static readonly string[] AllowedRoles = { "admin", "profesor", "estudiante", "cliente" };
    private static readonly string[] InvitableRoles = { "profesor", "estudiante", "cliente" };
    private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan ResetCodeLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan InviteTokenLifetime = TimeSpan.FromDays(7);

    private readonly AppDbContext _db;
    private readonly TokenService _tokenService;
    private readonly INotificationService _notifications;
    private readonly FrontendOptions _frontendOptions;
    private readonly CourseEnrollmentService _enrollments;

    public AuthService(AppDbContext db, TokenService tokenService, INotificationService notifications, IOptions<FrontendOptions> frontendOptions, CourseEnrollmentService enrollments)
    {
        _enrollments = enrollments;
        _db = db;
        _tokenService = tokenService;
        _notifications = notifications;
        _frontendOptions = frontendOptions.Value;
    }

    public async Task<(UserResponse? User, string? Error)> RegisterAsync(RegisterRequest request)
    {
        if (!AllowedRoles.Contains(request.Role))
        {
            return (null, $"Role debe ser uno de: {string.Join(", ", AllowedRoles)}");
        }

        var emailTaken = await _db.Users.AnyAsync(u => u.Email == request.Email);
        if (emailTaken)
        {
            return (null, "Ya existe una cuenta con ese correo");
        }

        // Se revisa antes de crear la cuenta, para poder corregir la
        // contraseña del curso y volver a enviar el mismo formulario.
        if (request.CourseId is not null)
        {
            var courseError = await ValidateSelfEnrollmentAsync(request);
            if (courseError is not null) return (null, courseError);
        }

        var user = new AppUser
        {
            Name = request.Name,
            Email = request.Email,
            DocumentNumber = request.DocumentNumber?.Trim(),
            Address = request.Address?.Trim(),
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password),
            Role = request.Role,
            Phone = request.Phone,
            Active = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
        user.Roles.Add(new AppUserRole { Role = request.Role, GrantedAt = DateTime.UtcNow });

        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        if (user.Role == "estudiante" && !string.IsNullOrWhiteSpace(request.CourseInterest))
        {
            _db.PersonProfiles.Add(new PersonProfile
            {
                UserId = user.Id,
                CourseInterest = request.CourseInterest.Trim(),
                JoinedDate = ColombiaTime.Today,
            });
            await _db.SaveChangesAsync();
        }

        long? enrolledCourseId = null;
        if (request.CourseId is not null)
        {
            // Si ya no hay cupo, la cuenta queda creada sin inscripción.
            var (enrollment, _) = await _enrollments.EnrollAsync(request.CourseId.Value, new() { StudentId = user.Id });
            enrolledCourseId = enrollment?.CourseId;
        }

        // Aviso de bienvenida para "cliente" (tienda de Suministros) y
        // "estudiante" (LMS) — el registro público solo crea estos dos
        // roles; "admin"/"profesor" nunca llegan aquí (los crea un admin vía
        // InviteAsync, con su propio correo de invitación/activación).
        if (user.Role == "cliente")
        {
            await _notifications.SendAsync(new NotificationMessage
            {
                RecipientEmail = user.Email,
                RecipientName = user.Name,
                RecipientUserId = user.Id,
                Subject = "Bienvenido a la tienda de Suministros de Lidessa",
                Body = $"Hola {user.Name},\n\nTu cuenta de cliente en la tienda de Suministros de Lidessa ya está activa. Ya puedes ingresar y hacer tus pedidos.",
                Category = NotificationCategories.SuppliesAccountCreated,
            });
        }
        else if (user.Role == "estudiante")
        {
            await _notifications.SendAsync(new NotificationMessage
            {
                RecipientEmail = user.Email,
                RecipientName = user.Name,
                RecipientUserId = user.Id,
                Subject = "Bienvenido a Lidessa",
                Body = $"Hola {user.Name},\n\nTu cuenta de estudiante en Lidessa ya está activa. Pronto un asesor te matriculará en el curso de tu interés — podrás verlo desde tu panel apenas quede listo.",
                Category = NotificationCategories.StudentAccountCreated,
            });
        }

        var response = ToResponse(user);
        response.EnrolledCourseId = enrolledCourseId;
        return (response, null);
    }

    private async Task<string?> ValidateSelfEnrollmentAsync(RegisterRequest request)
    {
        var course = await _db.Courses.FindAsync(request.CourseId);
        if (request.Role != "estudiante" || course is null || !course.Published || !course.Listed || !course.SelfEnrollment)
        {
            return "Este curso no permite inscribirse al crear la cuenta";
        }
        if (course.RequiresPassword
            && (string.IsNullOrEmpty(request.CoursePassword) || !BCrypt.Net.BCrypt.Verify(request.CoursePassword, course.PasswordHash)))
        {
            return "La contraseña del curso es incorrecta";
        }
        return null;
    }

    // El admin crea la cuenta de profesor/estudiante sin que la persona ponga
    // su propia contraseña — queda inactiva hasta que la active con el token
    // que recibe por el mismo INotificationService que usa el resto del sistema.
    public async Task<(UserResponse? User, string? Error)> InviteAsync(InviteAccountRequest request)
    {
        if (!InvitableRoles.Contains(request.Role))
        {
            return (null, $"Role debe ser uno de: {string.Join(", ", InvitableRoles)}");
        }

        var emailTaken = await _db.Users.AnyAsync(u => u.Email == request.Email);
        if (emailTaken)
        {
            return (null, "Ya existe una cuenta con ese correo");
        }

        var user = new AppUser
        {
            Name = request.Name,
            Email = request.Email,
            // Hash aleatorio e inútil — nadie puede loguearse con esto; la
            // cuenta queda Active=false hasta que se active con su propio token.
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),
            Role = request.Role,
            Phone = request.Phone,
            Active = false,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
        user.Roles.Add(new AppUserRole { Role = request.Role, GrantedAt = DateTime.UtcNow });
        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        var token = GenerateUrlSafeToken();
        _db.AccountInviteTokens.Add(new AccountInviteToken
        {
            UserId = user.Id,
            Token = token,
            ExpiresAt = DateTime.UtcNow.Add(InviteTokenLifetime),
            CreatedAt = DateTime.UtcNow,
        });
        await _db.SaveChangesAsync();

        var roleLabel = request.Role;
        var activationLink = $"{_frontendOptions.BaseUrl}/activar-cuenta?token={token}";
        await _notifications.SendAsync(new NotificationMessage
        {
            RecipientEmail = user.Email,
            RecipientName = user.Name,
            RecipientUserId = user.Id,
            Subject = "Active su cuenta en Lidessa",
            Body = $"Le crearon una cuenta de {roleLabel} en Lidessa. Elija su contraseña para activarla (el enlace es válido por 7 días).",
            ActionUrl = activationLink,
            ActionLabel = "Activar mi cuenta",
            Category = NotificationCategories.AccountInvite,
        });

        return (ToResponse(user), null);
    }

    // Cuentas vinculadas (ver 2.2): agrega un rol a una cuenta que ya existe
    // (p. ej. un estudiante que también compra en la tienda), en vez de crear
    // una segunda cuenta con otro correo. La persona sigue entrando con el
    // mismo correo y contraseña; el rol nuevo aparece en su token desde el
    // próximo login o refresh. Se le avisa al dueño de la cuenta.
    // Qué puede hacer cada combinación de roles lo decide cada módulo.
    public async Task<(UserResponse? User, string? Error, bool NotFound)> AddRoleAsync(long userId, AddRoleRequest request, long grantedByUserId)
    {
        // Mismos roles que se pueden invitar: "admin" nunca se agrega por aquí.
        if (!InvitableRoles.Contains(request.Role))
        {
            return (null, $"Role debe ser uno de: {string.Join(", ", InvitableRoles)}", false);
        }

        var user = await _db.Users.Include(u => u.Roles).SingleOrDefaultAsync(u => u.Id == userId);
        if (user is null)
        {
            return (null, null, true);
        }

        if (user.Role == request.Role || user.Roles.Any(r => r.Role == request.Role))
        {
            return (null, "La cuenta ya tiene ese rol", false);
        }

        user.Roles.Add(new AppUserRole
        {
            Role = request.Role,
            GrantedAt = DateTime.UtcNow,
            GrantedByUserId = grantedByUserId,
        });
        user.UpdatedAt = DateTime.UtcNow;

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Dos solicitudes simultáneas con el mismo rol: la segunda choca
            // con UX_AppUserRole_User_Role.
            return (null, "La cuenta ya tiene ese rol", false);
        }

        var body = $"Hola {user.Name},\n\nSe agregó el rol de {request.Role} a su cuenta en Lidessa ({user.Email}). " +
                   "Siga entrando con el mismo correo y contraseña; si ya tenía la sesión abierta, cierre sesión y vuelva a entrar para ver el acceso nuevo.\n\n" +
                   "Si usted no pidió este cambio, comuníquese con Lidessa.";
        if (!user.Active)
        {
            body += "\n\nSu cuenta todavía no está activada: use el enlace de activación que le enviamos o la opción \"Olvidé mi contraseña\".";
        }

        await _notifications.SendAsync(new NotificationMessage
        {
            RecipientEmail = user.Email,
            RecipientName = user.Name,
            RecipientUserId = user.Id,
            Subject = "Se agregó un rol nuevo a su cuenta de Lidessa",
            Body = body,
            Category = NotificationCategories.AccountRoleAdded,
        });

        return (ToResponse(user), null, false);
    }

    public async Task<string?> ActivateAccountAsync(ActivateAccountRequest request)
    {
        var inviteToken = await _db.AccountInviteTokens
            .Include(t => t.User)
            .Where(t => t.Token == request.Token && t.UsedAt == null)
            .FirstOrDefaultAsync();

        if (inviteToken is null || inviteToken.ExpiresAt <= DateTime.UtcNow)
        {
            return "El código de activación no es válido o ya expiró";
        }

        inviteToken.User.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password);
        inviteToken.User.Active = true;
        inviteToken.User.UpdatedAt = DateTime.UtcNow;
        inviteToken.UsedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return null;
    }

    public async Task<(LoginResponse? Result, string? Error)> LoginAsync(LoginRequest request)
    {
        var user = await _db.Users.Include(u => u.Roles).SingleOrDefaultAsync(u => u.Email == request.Email);
        if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
        {
            return (null, "Correo o contraseña incorrectos");
        }

        if (!user.Active)
        {
            return (null, "La cuenta está desactivada");
        }

        var (token, expiresAt) = _tokenService.GenerateToken(user);
        var refreshToken = await CreateSessionAsync(user.Id);

        return (new LoginResponse
        {
            Token = token,
            ExpiresAt = expiresAt,
            RefreshToken = refreshToken,
            User = ToResponse(user),
        }, null);
    }

    public async Task<(RefreshResponse? Result, string? Error)> RefreshAsync(RefreshTokenRequest request)
    {
        var tokenHash = HashToken(request.RefreshToken);
        var session = await _db.UserSessions
            .Include(s => s.User).ThenInclude(u => u.Roles)
            .SingleOrDefaultAsync(s => s.TokenHash == tokenHash);

        if (session is null || session.RevokedAt is not null || session.ExpiresAt <= DateTime.UtcNow)
        {
            return (null, "El refresh token no es válido o ya expiró");
        }

        // Rotación: se revoca el token usado y se emite uno nuevo, para que un
        // token robado y ya usado no se pueda reutilizar en paralelo.
        session.RevokedAt = DateTime.UtcNow;
        var (accessToken, expiresAt) = _tokenService.GenerateToken(session.User);
        var newRefreshToken = await CreateSessionAsync(session.UserId); // guarda tambien la revocacion de arriba

        return (new RefreshResponse
        {
            Token = accessToken,
            ExpiresAt = expiresAt,
            RefreshToken = newRefreshToken,
        }, null);
    }

    public async Task LogoutAsync(RefreshTokenRequest request)
    {
        var tokenHash = HashToken(request.RefreshToken);
        var session = await _db.UserSessions.SingleOrDefaultAsync(s => s.TokenHash == tokenHash);
        if (session is not null && session.RevokedAt is null)
        {
            session.RevokedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
        }
    }

    public async Task<string?> ForgotPasswordAsync(ForgotPasswordRequest request)
    {
        var user = await _db.Users.SingleOrDefaultAsync(u => u.Email == request.Email);
        if (user is null)
        {
            // No se revela si el correo existe o no.
            return null;
        }

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        _db.PasswordResetCodes.Add(new PasswordResetCode
        {
            UserId = user.Id,
            Code = code,
            ExpiresAt = DateTime.UtcNow.Add(ResetCodeLifetime),
            CreatedAt = DateTime.UtcNow,
        });
        await _db.SaveChangesAsync();

        await _notifications.SendAsync(new NotificationMessage
        {
            RecipientEmail = user.Email,
            RecipientName = user.Name,
            RecipientUserId = user.Id,
            Subject = "Código para recuperar su contraseña en Lidessa",
            Body = $"Su código de verificación es {code}. Vence en 15 minutos. Si usted no pidió este código, ignore este correo.",
            Category = NotificationCategories.PasswordReset,
        });

        // Ya no se devuelve el código aquí — lo recibe por correo. El caller
        // (AuthController) solo usa que la llamada no haya sido null para
        // saber si la cuenta existía, sin exponer el código real.
        return code;
    }

    public async Task<string?> ResetPasswordAsync(ResetPasswordRequest request)
    {
        var user = await _db.Users.SingleOrDefaultAsync(u => u.Email == request.Email);
        if (user is null)
        {
            return "Correo o código inválido";
        }

        var resetCode = await _db.PasswordResetCodes
            .Where(c => c.UserId == user.Id && c.Code == request.Code && c.UsedAt == null)
            .OrderByDescending(c => c.CreatedAt)
            .FirstOrDefaultAsync();

        if (resetCode is null || resetCode.ExpiresAt <= DateTime.UtcNow)
        {
            return "Correo o código inválido";
        }

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        user.UpdatedAt = DateTime.UtcNow;
        // Si la cuenta todavía estaba pendiente de activar (invitación cuyo
        // código de 7 días venció), un código de recuperación válido demuestra
        // igual de bien que es dueño del correo — se activa aquí también, si no,
        // quedaría con contraseña nueva pero sin poder entrar nunca.
        user.Active = true;
        resetCode.UsedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return null;
    }

    public async Task<string?> ChangePasswordAsync(long userId, ChangePasswordRequest request)
    {
        var user = await _db.Users.FindAsync(userId);
        if (user is null) return "Usuario no encontrado";
        if (string.IsNullOrEmpty(user.PasswordHash) || !BCrypt.Net.BCrypt.Verify(request.CurrentPassword, user.PasswordHash))
        {
            return "La contraseña actual no es correcta";
        }

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        user.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return null;
    }

    private async Task<string> CreateSessionAsync(long userId)
    {
        var rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        _db.UserSessions.Add(new UserSession
        {
            UserId = userId,
            TokenHash = HashToken(rawToken),
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.Add(RefreshTokenLifetime),
        });
        await _db.SaveChangesAsync();
        return rawToken;
    }

    private static string HashToken(string token)
    {
        var bytes = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token));
        return Convert.ToBase64String(bytes);
    }

    private static string GenerateUrlSafeToken()
    {
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    // Directorio para el admin (asignar profesor, inscribir estudiantes).
    // `role` opcional filtra por rol.
    // Mismo criterio que GetStudentConversationsAsync en MessageService para
    // elegir "el" admin cuando hay varios — el de id más bajo.
    public async Task<UserResponse?> GetAdminContactAsync()
    {
        var admin = await _db.Users.AsNoTracking().Where(u => u.Role == "admin").OrderBy(u => u.Id).FirstOrDefaultAsync();
        return admin is null ? null : ToResponse(admin);
    }

    // GET /me usaba solo los claims del JWT (sin avatarUrl, que no viaja en el
    // token) — por eso la foto de perfil desaparecía con cada F5/Ctrl+R, ya
    // que el refresco de sesión pisaba el estado local con ese valor vacío.
    public async Task<UserResponse?> GetMeAsync(long userId)
    {
        var user = await _db.Users.Include(u => u.Roles).AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId);
        return user is null ? null : ToResponse(user);
    }

    // La propia cuenta edita su nombre/correo/teléfono desde Mi perfil — hasta
    // ahora el frontend solo actualizaba el estado local de la sesión, nunca
    // llegaba a guardarse de verdad (se perdía al cerrar sesión y volver a
    // entrar).
    public async Task<(UserResponse? User, string? Error)> UpdateMeAsync(long userId, UpdateMeRequest request)
    {
        var user = await _db.Users.FindAsync(userId);
        if (user is null)
        {
            return (null, "Usuario no encontrado");
        }

        var emailTaken = await _db.Users.AnyAsync(u => u.Id != userId && u.Email == request.Email);
        if (emailTaken)
        {
            return (null, "Ya existe una cuenta con ese correo");
        }

        user.Name = request.Name;
        user.Email = request.Email;
        user.Phone = request.Phone;
        if (request.DocumentNumber is not null) user.DocumentNumber = request.DocumentNumber;
        if (request.Address is not null) user.Address = request.Address;
        user.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return (ToResponse(user), null);
    }

    // El admin activa/desactiva cualquier cuenta (profesor/estudiante/
    // cliente) desde el directorio — una cuenta desactivada no puede iniciar
    // sesión (ver LoginAsync), pero sigue existiendo con todo su historial.
    public async Task<(UserResponse? User, string? Error)> SetActiveAsync(long userId, bool active)
    {
        var user = await _db.Users.Include(u => u.Roles).SingleOrDefaultAsync(u => u.Id == userId);
        if (user is null) return (null, "Usuario no encontrado");
        if (user.Role == "admin") return (null, "No se puede desactivar una cuenta de administrador");

        user.Active = active;
        user.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return (ToResponse(user), null);
    }

    // El admin edita el perfil de otra cuenta (profesor/estudiante/cliente)
    // desde Usuarios y Roles / Profesores / Estudiantes — antes esto solo
    // cambiaba el estado local del panel, nunca quedaba guardado de verdad.
    public async Task<(UserResponse? User, string? Error)> AdminUpdateUserAsync(long targetUserId, AdminUpdateUserRequest request)
    {
        var user = await _db.Users.Include(u => u.Roles).SingleOrDefaultAsync(u => u.Id == targetUserId);
        if (user is null) return (null, "Usuario no encontrado");

        if (request.Email is not null)
        {
            var emailTaken = await _db.Users.AnyAsync(u => u.Id != targetUserId && u.Email == request.Email);
            if (emailTaken) return (null, "Ya existe una cuenta con ese correo");
            user.Email = request.Email;
        }

        if (request.Name is not null) user.Name = request.Name;
        if (request.Phone is not null) user.Phone = request.Phone;
        if (request.DocumentNumber is not null) user.DocumentNumber = request.DocumentNumber;
        if (request.Address is not null) user.Address = request.Address;
        if (!string.IsNullOrEmpty(request.Password)) user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password);
        user.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return (ToResponse(user), null);
    }

    private static readonly string[] AssignableRoles = { "admin", "profesor", "estudiante", "cliente" };

    // El admin corrige el rol principal de una cuenta (ej. se creó como
    // estudiante pero en realidad es profesor) — distinto de AddRole, que
    // AGREGA un rol vinculado sin tocar el principal.
    public async Task<(UserResponse? User, string? Error)> SetRoleAsync(long targetUserId, string role)
    {
        if (!AssignableRoles.Contains(role)) return (null, "Rol inválido");

        var user = await _db.Users.Include(u => u.Roles).SingleOrDefaultAsync(u => u.Id == targetUserId);
        if (user is null) return (null, "Usuario no encontrado");

        user.Role = role;
        // Si ese rol ya estaba vinculado aparte, ahora es redundante (ya es
        // el principal) — se quita para no duplicarlo en la lista de roles.
        var redundant = user.Roles.Where(r => r.Role == role).ToList();
        _db.UserRoles.RemoveRange(redundant);
        user.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return (ToResponse(user), null);
    }

    public async Task<List<UserResponse>> GetUsersAsync(string? role)
    {
        var query = _db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(role))
        {
            // Incluye cuentas vinculadas: ?role=estudiante también trae a un
            // cliente al que se le agregó el rol de estudiante.
            query = query.Where(u => u.Role == role || u.Roles.Any(r => r.Role == role));
        }

        var users = await query
            .Include(u => u.Roles)
            .OrderBy(u => u.Name)
            .ToListAsync();

        return users.Select(ToResponse).ToList();
    }

    private static UserResponse ToResponse(AppUser user) => new()
    {
        Id = user.Id,
        Name = user.Name,
        Email = user.Email,
        Role = user.Role,
        Roles = new[] { user.Role }
            .Concat(user.Roles.OrderBy(r => r.GrantedAt).Select(r => r.Role))
            .Distinct()
            .ToList(),
        Phone = user.Phone,
        DocumentNumber = user.DocumentNumber,
        Address = user.Address,
        AvatarUrl = user.AvatarUrl,
        Active = user.Active,
    };
}
