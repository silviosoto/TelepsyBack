using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TelePsy.BLL.Identity;
using TelePsy.BLL.Interfaces;
using TelePsy.Domain.DTOs;
using TelePsy.Domain.Entities;
using TelePsy.Domain.Exceptions;

namespace TelePsy.BLL.Services
{
    public class AuthService : IAuthService
    {
        private readonly UserManager<User> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly IConfiguration _configuration;
        private readonly TelePsy.DAL.Repositories.IUnitOfWork _unitOfWork;
        private readonly IFileStorageService _fileStorageService;
        private readonly IEmailService _emailService;
        private readonly IExternalAuthTokenValidator _externalAuthTokenValidator;

        public AuthService(UserManager<User> userManager, RoleManager<IdentityRole> roleManager,
            IConfiguration configuration, TelePsy.DAL.Repositories.IUnitOfWork unitOfWork, 
            IFileStorageService fileStorageService, IEmailService emailService,
            IExternalAuthTokenValidator externalAuthTokenValidator)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _configuration = configuration;
            _unitOfWork = unitOfWork;
            _fileStorageService = fileStorageService;
            _emailService = emailService;
            _externalAuthTokenValidator = externalAuthTokenValidator;
        }

        public async Task<AuthResponseDto> RegisterAsync(RegisterDto model, Microsoft.AspNetCore.Http.IFormFile? cvFile = null)
        {
            string? sanitizedRethus = null;
            if (model.Role == "Psychologist")
            {
                sanitizedRethus = model.Rethus?.Trim();
                if (string.IsNullOrEmpty(sanitizedRethus) || sanitizedRethus.Length > 10 || !sanitizedRethus.All(char.IsDigit))
                    throw new BusinessException("El número de ReTHUS es obligatorio para psicólogos y debe tener máximo 10 dígitos numéricos.");
            }

            var userExists = await _userManager.FindByEmailAsync(model.Email);
            if (userExists != null)
                throw new BusinessException("Ya existe una cuenta registrada con este correo electrónico.");

            var strategy = _unitOfWork.CreateExecutionStrategy();

            return await strategy.ExecuteAsync(async () =>
            {
                await _unitOfWork.BeginTransactionAsync();

                try
                {
                    User user = new User()
                    {
                        Email = model.Email,
                        SecurityStamp = Guid.NewGuid().ToString(),
                        UserName = model.Email
                    };

                    var result = await _userManager.CreateAsync(user, model.Password);
                    if (!result.Succeeded)
                    {
                        var errors = FormatIdentityErrors(result.Errors);
                        throw new BusinessException($"No se pudo crear la cuenta: {errors}");
                    }

                    // Create Person
                    var person = new Person
                    {
                        FirstName = model.FirstName,
                        LastName = model.LastName,
                        UserId = user.Id,
                        IsActive = true,
                        Gender = "No especificado",
                        PhoneNumber = "Sin número",
                        Address = "Sin dirección",
                        City = "Sin ciudad",
                        State = "Sin departamento",
                        Country = "Colombia"
                    };

                    await _unitOfWork.Repository<Person>().AddAsync(person);
                    await _unitOfWork.CompleteAsync();

                    if (!await _roleManager.RoleExistsAsync(model.Role))
                    {
                        var createRoleResult = await _roleManager.CreateAsync(new IdentityRole(model.Role));
                        if (!createRoleResult.Succeeded)
                        {
                            var roleCreationErrors = FormatIdentityErrors(createRoleResult.Errors);
                            throw new BusinessException($"No se pudo configurar el rol de la cuenta: {roleCreationErrors}");
                        }
                    }

                    var addToRoleResult = await _userManager.AddToRoleAsync(user, model.Role);
                    if (!addToRoleResult.Succeeded)
                    {
                        var roleErrors = FormatIdentityErrors(addToRoleResult.Errors);
                        throw new BusinessException($"No se pudo asignar el rol a la cuenta: {roleErrors}");
                    }

                    if (model.Role == "Patient")
                    {
                        var patient = new Patient
                        {
                            PersonId = person.Id,
                            IsActive = true,
                            Occupation = "No especificada",
                            EmergencyContact = "No especificado",
                            PreferredGender = "No especificado",
                            Interests = ""
                        };
                        await _unitOfWork.Repository<Patient>().AddAsync(patient);
                    }
                    else if (model.Role == "Psychologist")
                    {
                        var psychologist = new Psychologist
                        {
                            PersonId = person.Id,
                            IsActive = true,
                            LicenseNumber = sanitizedRethus!,
                            Specialization = "Pendiente",
                            University = "Pendiente",
                            Bio = "",
                            Hobbies = ""
                        };

                        if (cvFile != null)
                        {
                            try
                            {
                                // External IO before final DB commit
                                psychologist.CvPath = await _fileStorageService.SaveFileAsync(cvFile.OpenReadStream(), cvFile.FileName, "psychologist-cvs");
                            }
                            catch (Exception ex)
                            {
                                throw new BusinessException("No se pudo guardar tu hoja de vida (CV). Verifica el archivo e inténtalo nuevamente.", ex);
                            }
                        }

                        await _unitOfWork.Repository<Psychologist>().AddAsync(psychologist);
                    }

                    await _unitOfWork.CompleteAsync();
                    await _unitOfWork.CommitTransactionAsync();

                    // Non-critical operations after commit
                    try
                    {
                        await _emailService.SendWelcomeEmailAsync(user, model.FirstName);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error sending welcome email: {ex.Message}");
                    }

                    return await GenerateJwtToken(user);
                }
                catch (Exception)
                {
                    await _unitOfWork.RollbackTransactionAsync();
                    throw;
                }
            });
        }

        public async Task<AuthResponseDto> LoginAsync(LoginDto model)
        {
            var user = await _userManager.FindByEmailAsync(model.Email);
            if (user != null && await _userManager.CheckPasswordAsync(user, model.Password))
            {
                return await GenerateJwtToken(user);
            }

            throw new Exception("Invalid credentials");
        }

        public async Task<AuthResponseDto> GoogleLoginAsync(GoogleLoginDto model, CancellationToken cancellationToken = default)
        {
            var payload = await _externalAuthTokenValidator.ValidateGoogleTokenAsync(model.IdToken, cancellationToken);
            return await AuthenticateExternalUserAsync(payload, payload.FirstName, payload.LastName, cancellationToken);
        }

        private async Task<AuthResponseDto> AuthenticateExternalUserAsync(
            ExternalAuthPayload payload,
            string? providedFirstName,
            string? providedLastName,
            CancellationToken cancellationToken)
        {
            var loginInfo = new UserLoginInfo(payload.Provider, payload.ProviderUserId, payload.Provider);

            var user = await _userManager.FindByLoginAsync(payload.Provider, payload.ProviderUserId);

            if (user == null && !string.IsNullOrWhiteSpace(payload.Email))
            {
                user = await _userManager.FindByEmailAsync(payload.Email);
                if (user != null)
                {
                    if (!payload.EmailVerified)
                        throw new Exception($"La cuenta de {payload.Provider} debe tener un correo verificado para vincularla.");

                    var linkResult = await _userManager.AddLoginAsync(user, loginInfo);
                    if (!linkResult.Succeeded)
                    {
                        var linkErrors = string.Join(", ", linkResult.Errors.Select(e => e.Description));
                        throw new Exception($"No fue posible vincular el acceso con {payload.Provider}: {linkErrors}");
                    }
                }
            }

            if (user == null)
            {
                if (string.IsNullOrWhiteSpace(payload.Email))
                    throw new Exception($"No se pudo obtener el correo electrónico desde {payload.Provider}.");

                var firstName = ResolveExternalFirstName(providedFirstName, payload.Email);
                var lastName = NormalizeNamePart(providedLastName, 100);

                var strategy = _unitOfWork.CreateExecutionStrategy();
                user = await strategy.ExecuteAsync(async () =>
                {
                    await _unitOfWork.BeginTransactionAsync();

                    try
                    {
                        var newUser = new User
                        {
                            Email = payload.Email,
                            UserName = payload.Email,
                            EmailConfirmed = payload.EmailVerified,
                            SecurityStamp = Guid.NewGuid().ToString()
                        };

                        var createResult = await _userManager.CreateAsync(newUser);
                        if (!createResult.Succeeded)
                        {
                            var errors = string.Join(", ", createResult.Errors.Select(e => e.Description));
                            throw new Exception($"Error al registrar cuenta con {payload.Provider}: {errors}");
                        }

                        var addLoginResult = await _userManager.AddLoginAsync(newUser, loginInfo);
                        if (!addLoginResult.Succeeded)
                        {
                            var errors = string.Join(", ", addLoginResult.Errors.Select(e => e.Description));
                            throw new Exception($"Error al vincular cuenta con {payload.Provider}: {errors}");
                        }

                        var person = new Person
                        {
                            FirstName = firstName,
                            LastName = lastName,
                            UserId = newUser.Id,
                            IsActive = true,
                            Gender = "No especificado",
                            PhoneNumber = "Sin número",
                            Address = "Sin dirección",
                            City = "Sin ciudad",
                            State = "Sin departamento",
                            Country = "Colombia"
                        };

                        await _unitOfWork.Repository<Person>().AddAsync(person);
                        await _unitOfWork.CompleteAsync();

                        if (!await _roleManager.RoleExistsAsync("Patient"))
                            await _roleManager.CreateAsync(new IdentityRole("Patient"));

                        var roleResult = await _userManager.AddToRoleAsync(newUser, "Patient");
                        if (!roleResult.Succeeded)
                        {
                            var errors = string.Join(", ", roleResult.Errors.Select(e => e.Description));
                            throw new Exception($"Error al asignar rol de paciente: {errors}");
                        }

                        var patient = new Patient
                        {
                            PersonId = person.Id,
                            IsActive = true,
                            Occupation = "No especificada",
                            EmergencyContact = "No especificado",
                            PreferredGender = "No especificado",
                            Interests = ""
                        };

                        await _unitOfWork.Repository<Patient>().AddAsync(patient);
                        await _unitOfWork.CompleteAsync();
                        await _unitOfWork.CommitTransactionAsync();

                        return newUser;
                    }
                    catch (Exception)
                    {
                        await _unitOfWork.RollbackTransactionAsync();
                        throw;
                    }
                });

                try
                {
                    await _emailService.SendWelcomeEmailAsync(user, firstName);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error sending welcome email: {ex.Message}");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return await GenerateJwtToken(user, checkProfileCompletion: true);
        }

        private static bool IsBasicPatientProfileIncomplete(Person? person)
        {
            if (person == null)
                return true;

            var missingDateOfBirth = person.DateOfBirth.Year <= 1900;
            var missingCity = string.IsNullOrWhiteSpace(person.City)
                || string.Equals(person.City.Trim(), "Sin ciudad", StringComparison.OrdinalIgnoreCase);
            var missingDocumentType = string.IsNullOrWhiteSpace(person.DocumentType);
            var missingDocumentNumber = string.IsNullOrWhiteSpace(person.DocumentNumber);
            var missingGender = string.IsNullOrWhiteSpace(person.Gender)
                || string.Equals(person.Gender.Trim(), "No especificado", StringComparison.OrdinalIgnoreCase);

            return missingDateOfBirth || missingCity || missingDocumentType || missingDocumentNumber || missingGender;
        }

        private static string ResolveExternalFirstName(string? providedFirstName, string email)
        {
            var normalized = NormalizeNamePart(providedFirstName, 100);
            if (!string.IsNullOrWhiteSpace(normalized))
                return normalized;

            var localPart = email.Split('@')[0].Trim();
            var fallback = NormalizeNamePart(localPart, 100);
            return string.IsNullOrWhiteSpace(fallback) ? "Paciente" : fallback;
        }

        private static string FormatIdentityErrors(IEnumerable<IdentityError> errors)
        {
            var describer = new SpanishIdentityErrorDescriber();
            var messages = errors.Select(error =>
            {
                var description = error.Description ?? string.Empty;
                var looksLikeEnglishDefault = string.IsNullOrWhiteSpace(description)
                    || description.Contains("Password", StringComparison.OrdinalIgnoreCase)
                    || description.Contains("Username", StringComparison.OrdinalIgnoreCase)
                    || description.Contains("User name", StringComparison.OrdinalIgnoreCase)
                    || description.Contains("Email", StringComparison.OrdinalIgnoreCase)
                    || description.Contains("Role", StringComparison.OrdinalIgnoreCase)
                    || description.Contains("token", StringComparison.OrdinalIgnoreCase);

                if (!looksLikeEnglishDefault)
                    return description;

                return error.Code switch
                {
                    nameof(IdentityErrorDescriber.PasswordTooShort) => describer.PasswordTooShort(6).Description,
                    nameof(IdentityErrorDescriber.PasswordRequiresNonAlphanumeric) => describer.PasswordRequiresNonAlphanumeric().Description,
                    nameof(IdentityErrorDescriber.PasswordRequiresDigit) => describer.PasswordRequiresDigit().Description,
                    nameof(IdentityErrorDescriber.PasswordRequiresLower) => describer.PasswordRequiresLower().Description,
                    nameof(IdentityErrorDescriber.PasswordRequiresUpper) => describer.PasswordRequiresUpper().Description,
                    nameof(IdentityErrorDescriber.PasswordRequiresUniqueChars) => describer.PasswordRequiresUniqueChars(1).Description,
                    nameof(IdentityErrorDescriber.DuplicateUserName) => "Ya existe una cuenta registrada con este correo electrónico.",
                    nameof(IdentityErrorDescriber.DuplicateEmail) => "Ya existe una cuenta registrada con este correo electrónico.",
                    nameof(IdentityErrorDescriber.InvalidEmail) => "El correo electrónico no tiene un formato válido.",
                    nameof(IdentityErrorDescriber.InvalidUserName) => "El correo electrónico no tiene un formato válido.",
                    nameof(IdentityErrorDescriber.InvalidRoleName) => "El rol seleccionado no es válido.",
                    nameof(IdentityErrorDescriber.DuplicateRoleName) => "El rol ya existe.",
                    _ => describer.DefaultError().Description
                };
            });

            return string.Join(" ", messages.Distinct());
        }

        private static string NormalizeNamePart(string? value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            var trimmed = value.Trim();
            return trimmed.Length <= maxLength ? trimmed : trimmed.Substring(0, maxLength);
        }

        private async Task<AuthResponseDto> GenerateJwtToken(User user, bool checkProfileCompletion = false)
        {
            var userRoles = await _userManager.GetRolesAsync(user);
            var person = (await _unitOfWork.Repository<Person>().FindAsync(p => p.UserId == user.Id)).FirstOrDefault();
            var primaryRole = userRoles.Count > 0 ? userRoles[0] : null;
            var requiresProfileCompletion = checkProfileCompletion
                && string.Equals(primaryRole, "Patient", StringComparison.OrdinalIgnoreCase)
                && IsBasicPatientProfileIncomplete(person);

            var authClaims = new List<Claim>
            {
                new Claim(ClaimTypes.Name, user.UserName),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new Claim(ClaimTypes.NameIdentifier, user.Id),
                new Claim("FirstName", person?.FirstName ?? ""),
                new Claim("LastName", person?.LastName ?? "")
            };

            foreach (var userRole in userRoles)
            {
                authClaims.Add(new Claim(ClaimTypes.Role, userRole));
            }

            var authSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_configuration["Jwt:Key"]));

            var token = new JwtSecurityToken(
                issuer: _configuration["Jwt:Issuer"],
                audience: _configuration["Jwt:Audience"],
                expires: DateTime.UtcNow.AddHours(1),
                claims: authClaims,
                signingCredentials: new SigningCredentials(authSigningKey, SecurityAlgorithms.HmacSha256)
            );

            return new AuthResponseDto
            {
                Token = new JwtSecurityTokenHandler().WriteToken(token),
                UserId = user.Id,
                Email = user.Email,
                Role = primaryRole,
                FirstName = person?.FirstName ?? "",
                LastName = person?.LastName ?? "",
                RequiresProfileCompletion = requiresProfileCompletion
            };
        }

        public async Task<string> ForgotPasswordAsync(string email)
        {
            var user = await _userManager.FindByEmailAsync(email);
            
            // Security: Don't disclose if user exists
            if (user != null)
            {
                var token = await _userManager.GeneratePasswordResetTokenAsync(user);
                
                // Construct reset link
                var frontendUrl = _configuration["FrontendUrl"] ?? "http://localhost:3000";
                var resetLink = $"{frontendUrl}/reset-password?token={Uri.EscapeDataString(token)}&email={Uri.EscapeDataString(email)}";
                
                await _emailService.SendPasswordResetEmailAsync(user, resetLink);
                return "Si el correo está registrado, recibirás un enlace de recuperación.";
            }

            return "Si el correo está registrado, recibirás un enlace de recuperación.";
        }

        public async Task<bool> ResetPasswordAsync(ResetPasswordDto model)
        {
            var user = await _userManager.FindByEmailAsync(model.Email);
            if (user == null)
                throw new Exception("User not found");

            var result = await _userManager.ResetPasswordAsync(user, model.Token, model.NewPassword);
            if (!result.Succeeded)
            {
                var errors = string.Join(", ", result.Errors.Select(e => e.Description));
                throw new Exception($"Password reset failed: {errors}");
            }

            return true;
        }
    }
}
