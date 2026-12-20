using Microsoft.Extensions.Configuration;
using Resend;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TelePsy.BLL.Interfaces;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.Constants;
using TelePsy.Domain.Entities;

namespace TelePsy.BLL.Services
{
    public class EmailService : IEmailService
    {
        private const string BrandName = "Salumia";
        private const string BrandTagline = "Tu espacio seguro de bienestar emocional";
        private const string WhatsAppUrlKey = "Social_WhatsAppUrl";
        private static readonly CultureInfo SpanishCulture = new("es-CO");

        private readonly IResend _resend;
        private readonly string _fallbackFromEmail;
        private readonly string _frontendUrl;
        private readonly IUnitOfWork? _unitOfWork;

        public EmailService(IResend resend, IConfiguration configuration, IUnitOfWork? unitOfWork = null)
        {
            _resend = resend;
            _fallbackFromEmail = configuration["Resend:FromEmail"] ?? "onboarding@resend.dev";
            _frontendUrl = (configuration["FrontendUrl"] ?? "http://localhost:3000").TrimEnd('/');
            _unitOfWork = unitOfWork;
        }

        private sealed record EmailRuntimeSettings(
            string FromName,
            string FromEmail,
            string ReplyToEmail,
            string SupportEmail,
            string WhatsAppUrl)
        {
            public string FormattedFrom =>
                FromEmail.Contains('<')
                    ? FromEmail
                    : $"{FromName} <{FromEmail}>";
        }

        private async Task<EmailRuntimeSettings> ResolveRuntimeSettingsAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var fromName = BrandName;
            var fromEmail = _fallbackFromEmail;
            var replyToEmail = string.Empty;
            var supportEmail = string.Empty;
            var whatsAppUrl = string.Empty;

            if (_unitOfWork != null)
            {
                var keys = EmailConfigurationKeys.All.Append(WhatsAppUrlKey).ToArray();
                var configs = await _unitOfWork.Repository<GlobalConfiguration>()
                    .GetAsync(c => keys.Contains(c.Key));

                if (configs != null)
                {
                    var map = configs
                        .GroupBy(c => c.Key)
                        .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdated).First().Value?.Trim() ?? string.Empty);

                    if (map.TryGetValue(EmailConfigurationKeys.FromName, out var dbFromName) && !string.IsNullOrWhiteSpace(dbFromName))
                    {
                        fromName = dbFromName;
                    }
                    if (map.TryGetValue(EmailConfigurationKeys.FromEmail, out var dbFromEmail) && !string.IsNullOrWhiteSpace(dbFromEmail))
                    {
                        fromEmail = dbFromEmail;
                    }
                    if (map.TryGetValue(EmailConfigurationKeys.ReplyToEmail, out var dbReplyTo) && !string.IsNullOrWhiteSpace(dbReplyTo))
                    {
                        replyToEmail = dbReplyTo;
                    }
                    if (map.TryGetValue(EmailConfigurationKeys.SupportEmail, out var dbSupport) && !string.IsNullOrWhiteSpace(dbSupport))
                    {
                        supportEmail = dbSupport;
                    }
                    if (map.TryGetValue(WhatsAppUrlKey, out var dbWhatsApp) && IsSafeHttpUrl(dbWhatsApp))
                    {
                        whatsAppUrl = dbWhatsApp;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(supportEmail))
            {
                supportEmail = !string.IsNullOrWhiteSpace(replyToEmail) ? replyToEmail : string.Empty;
            }

            return new EmailRuntimeSettings(fromName, fromEmail, replyToEmail, supportEmail, whatsAppUrl);
        }

        private static EmailMessage BuildMessage(EmailRuntimeSettings settings, string toEmail, string subject, string htmlBody)
        {
            EmailAddress fromAddress = settings.FromEmail.Contains('<')
                ? settings.FromEmail
                : new EmailAddress
                {
                    DisplayName = settings.FromName,
                    Email = settings.FromEmail
                };

            var message = new EmailMessage
            {
                From = fromAddress,
                Subject = subject,
                HtmlBody = htmlBody
            };
            message.To.Add(toEmail);

            if (!string.IsNullOrWhiteSpace(settings.ReplyToEmail))
            {
                message.ReplyTo = settings.ReplyToEmail;
            }

            return message;
        }

        public async Task SendAppointmentNotificationAsync(Appointment appointment)
        {
            if (appointment?.Psychologist?.Person?.User == null || string.IsNullOrWhiteSpace(appointment.Psychologist.Person.User.Email))
            {
                throw new ArgumentException("Psychologist user information is missing.");
            }

            var settings = await ResolveRuntimeSettingsAsync();
            var psychologistEmail = appointment.Psychologist.Person.User.Email;
            var psychologistName = FormatFullName(appointment.Psychologist.Person.FirstName, appointment.Psychologist.Person.LastName, "Especialista");
            var patientName = FormatFullName(appointment.Patient?.Person?.FirstName, appointment.Patient?.Person?.LastName, "Paciente");
            var appointmentDate = FormatDateSpanish(appointment.ScheduledTime);
            var appointmentTime = FormatTimeSpanish(appointment.ScheduledTime);
            var therapyName = string.IsNullOrWhiteSpace(appointment.Therapy?.Name) ? "Sesión psicológica" : appointment.Therapy!.Name;
            var durationText = appointment.DurationMinutes > 0 ? $"{appointment.DurationMinutes} minutos" : "45 minutos";
            var agendaLink = $"{_frontendUrl}/dashboard/psychologist/appointments";

            var rows = new List<(string Label, string Value)>
            {
                ("Paciente", patientName),
                ("Tipo de terapia", therapyName),
                ("Fecha", appointmentDate),
                ("Hora", appointmentTime),
                ("Duración", durationText)
            };

            var bodyHtml = new StringBuilder();
            bodyHtml.Append($@"<p style=""margin:0 0 16px 0;font-size:16px;line-height:1.65;color:#334155;"">Hola, <strong style=""color:#0F172A;"">{Encode(psychologistName)}</strong>:</p>");
            bodyHtml.Append($@"<p style=""margin:0 0 22px 0;font-size:15px;line-height:1.65;color:#334155;"">Tienes una nueva videoconsulta confirmada en <strong>{BrandName}</strong>. El espacio ya quedó reservado en tu agenda y la sala privada estará lista al momento de iniciar.</p>");
            bodyHtml.Append(RenderDetailsCard("Resumen de la sesión", rows));
            bodyHtml.Append(RenderPrimaryButton("Ver cita en mi agenda", agendaLink, "#4F46E5"));
            bodyHtml.Append(RenderCalloutBox(
                "Recordatorio para anfitriones",
                "Al ingresar desde tu panel de citas podrás admitir al paciente desde la sala de espera y registrar la nota de evolución al finalizar.",
                "#EEF2FF",
                "#4F46E5",
                "#312E81"));

            var html = RenderBrandLayout(
                preheader: $"Nueva sesión confirmada con {patientName} el {appointmentDate} a las {appointmentTime}.",
                badgeText: "NUEVA RESERVA CONFIRMADA",
                badgeBg: "#EEF2FF",
                badgeColor: "#4338CA",
                headline: "Tienes una nueva cita en tu agenda",
                bodyHtml: bodyHtml.ToString(),
                settings: settings);

            var subject = $"Nueva cita confirmada en {BrandName} — {patientName} ({appointment.ScheduledTime:dd/MM}, {appointmentTime})";
            var message = BuildMessage(settings, psychologistEmail, subject, html);
            await _resend.EmailSendAsync(message);
        }

        public async Task SendWelcomeEmailAsync(User user, string firstName)
        {
            var settings = await ResolveRuntimeSettingsAsync();
            var displayName = string.IsNullOrWhiteSpace(firstName) ? "bienvenido" : firstName.Trim();
            var matchUrl = $"{_frontendUrl}/match";
            var portalUrl = _frontendUrl;

            var bodyHtml = new StringBuilder();
            bodyHtml.Append($@"<p style=""margin:0 0 16px 0;font-size:16px;line-height:1.65;color:#334155;"">Hola, <strong style=""color:#0F172A;"">{Encode(displayName)}</strong>:</p>");
            bodyHtml.Append($@"<p style=""margin:0 0 22px 0;font-size:15px;line-height:1.65;color:#334155;"">Dar el primer paso para cuidar tu bienestar emocional es una gran decisión. Ya haces parte de <strong>{BrandName}</strong>, un espacio profesional, confidencial y cercano diseñado para acompañarte a tu ritmo.</p>");

            bodyHtml.Append(@"
                <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""margin:0 0 24px 0;background-color:#F8FAFC;border:1px solid #E2E8F0;border-radius:12px;"">
                    <tr>
                        <td style=""padding:20px 22px;"">
                            <p style=""margin:0 0 14px 0;font-size:13px;font-weight:700;letter-spacing:0.06em;text-transform:uppercase;color:#4F46E5;"">Cómo empezar hoy</p>
                            <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"">
                                <tr>
                                    <td valign=""top"" width=""28"" style=""padding:0 0 12px 0;font-size:14px;font-weight:700;color:#4F46E5;"">1.</td>
                                    <td style=""padding:0 0 12px 0;font-size:14px;line-height:1.55;color:#334155;""><strong style=""color:#0F172A;"">Encuentra a tu especialista ideal:</strong> filtra por especialidad, horario y afinidad con psicólogos verificados.</td>
                                </tr>
                                <tr>
                                    <td valign=""top"" width=""28"" style=""padding:0 0 12px 0;font-size:14px;font-weight:700;color:#0EA5E9;"">2.</td>
                                    <td style=""padding:0 0 12px 0;font-size:14px;line-height:1.55;color:#334155;""><strong style=""color:#0F172A;"">Agenda a tu medida:</strong> reserva sesiones individuales o paquetes con descuento preferencial.</td>
                                </tr>
                                <tr>
                                    <td valign=""top"" width=""28"" style=""padding:0;font-size:14px;font-weight:700;color:#14B8A6;"">3.</td>
                                    <td style=""padding:0;font-size:14px;line-height:1.55;color:#334155;""><strong style=""color:#0F172A;"">Conéctate en privado:</strong> accede a tus videoconsultas cifradas desde tu computador o celular, sin instalar nada.</td>
                                </tr>
                            </table>
                        </td>
                    </tr>
                </table>");

            bodyHtml.Append(RenderPrimaryButton($"Explorar especialistas en {BrandName}", matchUrl, "#4F46E5"));
            bodyHtml.Append($@"<p style=""margin:0;font-size:13px;line-height:1.6;color:#64748B;text-align:center;"">También puedes ingresar en cualquier momento desde <a href=""{Encode(portalUrl)}"" style=""color:#4F46E5;text-decoration:underline;"">{Encode(portalUrl)}</a>.</p>");

            var html = RenderBrandLayout(
                preheader: $"Tu cuenta en {BrandName} está lista. Descubre psicólogos verificados y agenda tu primera sesión.",
                badgeText: "BIENVENIDA",
                badgeBg: "#EEF2FF",
                badgeColor: "#4338CA",
                headline: $"Te damos la bienvenida a {BrandName}",
                bodyHtml: bodyHtml.ToString(),
                settings: settings);

            var subject = $"¡Te damos la bienvenida a {BrandName}! Tu espacio de bienestar está listo";
            var message = BuildMessage(settings, user.Email!, subject, html);
            await _resend.EmailSendAsync(message);
        }

        public async Task SendPaymentConfirmationAsync(Appointment appointment)
        {
            if (appointment?.Patient?.Person?.User == null || string.IsNullOrWhiteSpace(appointment.Patient.Person.User.Email))
            {
                throw new ArgumentException("Patient user information is missing.");
            }

            var settings = await ResolveRuntimeSettingsAsync();
            var patientEmail = appointment.Patient.Person.User.Email;
            var patientName = string.IsNullOrWhiteSpace(appointment.Patient.Person.FirstName)
                ? "Paciente"
                : appointment.Patient.Person.FirstName.Trim();
            var psychologistName = FormatFullName(appointment.Psychologist?.Person?.FirstName, appointment.Psychologist?.Person?.LastName, "Especialista asignado");
            var therapyName = string.IsNullOrWhiteSpace(appointment.Therapy?.Name) ? "Sesión psicológica" : appointment.Therapy!.Name;
            var appointmentDate = FormatDateSpanish(appointment.ScheduledTime);
            var appointmentTime = FormatTimeSpanish(appointment.ScheduledTime);
            var durationText = appointment.DurationMinutes > 0 ? $"{appointment.DurationMinutes} minutos" : "45 minutos";
            var sessionLink = $"{_frontendUrl}/session/{appointment.Id}";
            var isPackageRedemption = appointment.SessionPackage != null && appointment.SessionPackage.UsedSessions > 1;

            var confirmationIntro = isPackageRedemption
                ? "Se ha descontado una sesión de tu paquete activo y tu cita ha sido confirmada."
                : "Tu pago ha sido procesado correctamente y tu cita ha sido confirmada.";

            var rows = new List<(string Label, string Value)>
            {
                ("Especialista", psychologistName),
                ("Servicio", therapyName),
                ("Fecha", appointmentDate),
                ("Hora", appointmentTime),
                ("Duración", durationText)
            };

            if (appointment.SessionPackage != null)
            {
                var remaining = Math.Max(0, appointment.SessionPackage.TotalSessions - appointment.SessionPackage.UsedSessions);
                rows.Add(("Tu paquete activo", $"Sesión {appointment.SessionPackage.UsedSessions} de {appointment.SessionPackage.TotalSessions} ({remaining} disponibles)"));
            }

            var bodyHtml = new StringBuilder();
            bodyHtml.Append($@"<p style=""margin:0 0 16px 0;font-size:16px;line-height:1.65;color:#334155;"">Hola, <strong style=""color:#0F172A;"">{Encode(patientName)}</strong>:</p>");
            bodyHtml.Append($@"<p style=""margin:0 0 22px 0;font-size:15px;line-height:1.65;color:#334155;"">{Encode(confirmationIntro)} Aquí tienes todos los detalles y el acceso directo a tu videoconsulta privada.</p>");
            bodyHtml.Append(RenderDetailsCard("Detalles de tu cita", rows));
            bodyHtml.Append(RenderPrimaryButton($"Ingresar a mi videoconsulta en {BrandName}", sessionLink, "#10B981"));
            bodyHtml.Append(RenderFallbackUrl(sessionLink));
            bodyHtml.Append(RenderCalloutBox(
                "Prepara tu momento de bienestar",
                "• Busca un lugar tranquilo y privado donde te sientas cómodo.<br/>• Verifica tu conexión a internet, cámara y micrófono unos minutos antes.<br/>• Al entrar al enlace aguardarás en la sala de espera hasta que tu psicólogo te dé acceso.",
                "#ECFDF5",
                "#10B981",
                "#065F46"));

            var html = RenderBrandLayout(
                preheader: $"Cita confirmada con {psychologistName} el {appointmentDate} a las {appointmentTime}. Incluye tu enlace privado.",
                badgeText: "CITA CONFIRMADA",
                badgeBg: "#ECFDF5",
                badgeColor: "#047857",
                headline: "¡Todo listo para tu próxima sesión!",
                bodyHtml: bodyHtml.ToString(),
                settings: settings);

            var subject = $"Tu cita en {BrandName} está confirmada — {appointment.ScheduledTime:dd/MM} a las {appointmentTime}";
            var message = BuildMessage(settings, patientEmail, subject, html);
            await _resend.EmailSendAsync(message);
        }

        public async Task SendAppointmentChangeNotificationAsync(Appointment appointment, string reason, string role)
        {
            if (appointment == null)
            {
                throw new ArgumentNullException(nameof(appointment));
            }

            var settings = await ResolveRuntimeSettingsAsync();

            var notifyPsychologist = string.Equals(role, "Patient", StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, "Both", StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, "System", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(role);

            var notifyPatient = string.Equals(role, "Psychologist", StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, "Both", StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, "System", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(role);

            var appointmentDate = FormatDateSpanish(appointment.ScheduledTime);
            var appointmentTime = FormatTimeSpanish(appointment.ScheduledTime);
            var errors = new List<Exception>();

            if (notifyPsychologist)
            {
                var psychologistEmail = appointment.Psychologist?.Person?.User?.Email;
                if (!string.IsNullOrWhiteSpace(psychologistEmail))
                {
                    try
                    {
                        var psychologistName = FormatFullName(appointment.Psychologist?.Person?.FirstName, appointment.Psychologist?.Person?.LastName, "Especialista");
                        var patientName = FormatFullName(appointment.Patient?.Person?.FirstName, appointment.Patient?.Person?.LastName, string.Empty);

                        await SendChangeEmailAsync(
                            settings: settings,
                            recipientEmail: psychologistEmail,
                            recipientName: psychologistName,
                            isPatientRecipient: false,
                            reason: reason,
                            appointmentDate: appointmentDate,
                            appointmentTime: appointmentTime,
                            counterpartLabel: "Paciente",
                            counterpartName: patientName);
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex);
                    }
                }
            }

            if (notifyPatient)
            {
                var patientEmail = appointment.Patient?.Person?.User?.Email;
                if (!string.IsNullOrWhiteSpace(patientEmail))
                {
                    try
                    {
                        var patientName = string.IsNullOrWhiteSpace(appointment.Patient?.Person?.FirstName)
                            ? "Paciente"
                            : appointment.Patient!.Person!.FirstName.Trim();
                        var psychologistName = FormatFullName(appointment.Psychologist?.Person?.FirstName, appointment.Psychologist?.Person?.LastName, string.Empty);

                        await SendChangeEmailAsync(
                            settings: settings,
                            recipientEmail: patientEmail,
                            recipientName: patientName,
                            isPatientRecipient: true,
                            reason: reason,
                            appointmentDate: appointmentDate,
                            appointmentTime: appointmentTime,
                            counterpartLabel: "Especialista",
                            counterpartName: psychologistName);
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex);
                    }
                }
            }

            if (errors.Count == 1)
            {
                throw errors[0];
            }
            if (errors.Count > 1)
            {
                throw new AggregateException("One or more appointment change emails failed to send.", errors);
            }
        }

        private async Task SendChangeEmailAsync(
            EmailRuntimeSettings settings,
            string recipientEmail,
            string recipientName,
            bool isPatientRecipient,
            string reason,
            string appointmentDate,
            string appointmentTime,
            string counterpartLabel,
            string counterpartName)
        {
            var normalizedReason = string.IsNullOrWhiteSpace(reason) ? "Actualización de cita" : reason.Trim();
            var isCancelled = normalizedReason.Contains("Cancel", StringComparison.OrdinalIgnoreCase);
            var isRescheduled = normalizedReason.Contains("Reagend", StringComparison.OrdinalIgnoreCase)
                || normalizedReason.Contains("Reprogram", StringComparison.OrdinalIgnoreCase);
            var isCompleted = normalizedReason.Contains("Complet", StringComparison.OrdinalIgnoreCase);

            var (badgeText, badgeBg, badgeColor, headline, ctaColor) = isCancelled
                ? ("CITA CANCELADA", "#FEF2F2", "#B91C1C", "Tu cita ha sido cancelada", "#4F46E5")
                : isRescheduled
                    ? ("CITA REPROGRAMADA", "#EEF2FF", "#4338CA", "Tu cita tiene un nuevo horario", "#4F46E5")
                    : isCompleted
                        ? ("SESIÓN COMPLETADA", "#ECFDF5", "#047857", "Tu sesión ha finalizado", "#10B981")
                        : ("ACTUALIZACIÓN DE CITA", "#FFFBEB", "#B45309", "Hay una actualización en tu cita", "#4F46E5");

            var ctaUrl = isPatientRecipient
                ? $"{_frontendUrl}/dashboard/patient/appointments"
                : $"{_frontendUrl}/dashboard/psychologist/appointments";

            var ctaText = isCompleted && isPatientRecipient
                ? "Calificar mi experiencia en Salumia"
                : "Revisar mis citas en Salumia";

            var rows = new List<(string Label, string Value)>();
            if (!string.IsNullOrWhiteSpace(counterpartName))
            {
                rows.Add((counterpartLabel, counterpartName));
            }
            rows.Add(("Estado / Motivo", normalizedReason));
            rows.Add(("Fecha", appointmentDate));
            rows.Add(("Hora", appointmentTime));

            var introCopy = isCompleted && isPatientRecipient
                ? $"Gracias por confiar en <strong>{BrandName}</strong>. Tu sesión fue marcada como completada y tu opinión nos ayuda a seguir ofreciendo una atención de excelencia."
                : isRescheduled
                    ? $"Te confirmamos que el horario de tu cita en <strong>{BrandName}</strong> ha sido actualizado correctamente."
                    : isCancelled
                        ? $"Queremos informarte que la siguiente cita en <strong>{BrandName}</strong> fue cancelada. Si deseas agendar un nuevo espacio, puedes hacerlo cuando quieras desde tu panel."
                        : $"Queremos mantenerte al tanto: se registró una actualización reciente en tu cita programada en <strong>{BrandName}</strong>.";

            var bodyHtml = new StringBuilder();
            bodyHtml.Append($@"<p style=""margin:0 0 16px 0;font-size:16px;line-height:1.65;color:#334155;"">Hola, <strong style=""color:#0F172A;"">{Encode(recipientName)}</strong>:</p>");
            bodyHtml.Append($@"<p style=""margin:0 0 22px 0;font-size:15px;line-height:1.65;color:#334155;"">{introCopy}</p>");
            bodyHtml.Append(RenderDetailsCard("Información actualizada", rows));
            bodyHtml.Append(RenderPrimaryButton(ctaText, ctaUrl, ctaColor));

            var html = RenderBrandLayout(
                preheader: $"{normalizedReason} — {appointmentDate} a las {appointmentTime}. Revisa los detalles en {BrandName}.",
                badgeText: badgeText,
                badgeBg: badgeBg,
                badgeColor: badgeColor,
                headline: headline,
                bodyHtml: bodyHtml.ToString(),
                settings: settings);

            var subject = isPatientRecipient
                ? $"Actualización de tu cita en {BrandName} — {normalizedReason}"
                : $"Actualización de cita en {BrandName} — {normalizedReason}";

            var message = BuildMessage(settings, recipientEmail, subject, html);
            await _resend.EmailSendAsync(message);
        }

        public async Task SendPasswordResetEmailAsync(User user, string resetLink)
        {
            var settings = await ResolveRuntimeSettingsAsync();

            var bodyHtml = new StringBuilder();
            bodyHtml.Append($@"<p style=""margin:0 0 16px 0;font-size:16px;line-height:1.65;color:#334155;"">Hola:</p>");
            bodyHtml.Append($@"<p style=""margin:0 0 22px 0;font-size:15px;line-height:1.65;color:#334155;"">Recibimos una solicitud para restablecer la contraseña de tu cuenta en <strong>{BrandName}</strong>. Usa el siguiente botón para elegir una nueva contraseña de forma segura.</p>");
            bodyHtml.Append(RenderPrimaryButton("Crear nueva contraseña", resetLink, "#4F46E5"));
            bodyHtml.Append(RenderFallbackUrl(resetLink));
            bodyHtml.Append(RenderCalloutBox(
                "Importante para tu seguridad",
                "Este enlace es personal y caducará automáticamente en <strong>2 horas</strong>. Si no realizaste esta solicitud, puedes ignorar este correo con tranquilidad: tu contraseña actual seguirá intacta.",
                "#FFFBEB",
                "#D97706",
                "#92400E"));

            var html = RenderBrandLayout(
                preheader: $"Recibimos tu solicitud para cambiar la contraseña en {BrandName}. Enlace válido por 2 horas.",
                badgeText: "SEGURIDAD DE CUENTA",
                badgeBg: "#EEF2FF",
                badgeColor: "#4338CA",
                headline: "Restablece tu contraseña",
                bodyHtml: bodyHtml.ToString(),
                settings: settings);

            var subject = $"Restablece tu contraseña en {BrandName}";
            var message = BuildMessage(settings, user.Email!, subject, html);
            await _resend.EmailSendAsync(message);
        }

        public async Task SendTestEmailAsync(string recipientEmail, CancellationToken cancellationToken = default)
        {
            var settings = await ResolveRuntimeSettingsAsync(cancellationToken);

            var rows = new List<(string Label, string Value)>
            {
                ("Nombre del remitente", settings.FromName),
                ("Correo remitente", settings.FromEmail),
                ("Correo de respuesta (Reply-To)", string.IsNullOrWhiteSpace(settings.ReplyToEmail) ? "No configurado" : settings.ReplyToEmail),
                ("Correo de soporte (pie de página)", string.IsNullOrWhiteSpace(settings.SupportEmail) ? "No configurado" : settings.SupportEmail),
                ("Fecha de prueba (UTC)", DateTime.UtcNow.ToString("dd/MM/yyyy HH:mm 'UTC'", SpanishCulture))
            };

            var bodyHtml = new StringBuilder();
            bodyHtml.Append($@"<p style=""margin:0 0 16px 0;font-size:16px;line-height:1.65;color:#334155;"">Hola, equipo de <strong style=""color:#0F172A;"">{BrandName}</strong>:</p>");
            bodyHtml.Append($@"<p style=""margin:0 0 22px 0;font-size:15px;line-height:1.65;color:#334155;"">Este es un correo de verificación enviado desde el panel de administración. Confirma que tu configuración de envío con Resend y la identidad visual de <strong>{BrandName}</strong> están funcionando correctamente.</p>");
            bodyHtml.Append(RenderDetailsCard("Parámetros activos de correo", rows));
            bodyHtml.Append(RenderPrimaryButton($"Abrir panel de {BrandName}", $"{_frontendUrl}/dashboard/admin/settings", "#4F46E5"));

            var html = RenderBrandLayout(
                preheader: $"Verificación exitosa de los parámetros de correo electrónico en {BrandName}.",
                badgeText: "CONFIGURACIÓN VERIFICADA",
                badgeBg: "#ECFDF5",
                badgeColor: "#047857",
                headline: "Correo de prueba enviado con éxito",
                bodyHtml: bodyHtml.ToString(),
                settings: settings);

            var subject = $"Correo de prueba — Configuración de {BrandName} verificada";
            var message = BuildMessage(settings, recipientEmail, subject, html);
            await _resend.EmailSendAsync(message, cancellationToken);
        }

        private static string RenderBrandLayout(
            string preheader,
            string badgeText,
            string badgeBg,
            string badgeColor,
            string headline,
            string bodyHtml,
            EmailRuntimeSettings settings)
        {
            var year = DateTime.UtcNow.Year;
            var supportLinks = new List<string>();
            if (!string.IsNullOrWhiteSpace(settings.SupportEmail))
            {
                var encodedEmail = Encode(settings.SupportEmail);
                supportLinks.Add($@"<a href=""mailto:{encodedEmail}"" style=""color:#4F46E5;text-decoration:none;font-weight:600;"">{encodedEmail}</a>");
            }
            if (!string.IsNullOrWhiteSpace(settings.WhatsAppUrl))
            {
                supportLinks.Add($@"<a href=""{Encode(settings.WhatsAppUrl)}"" style=""color:#0D9488;text-decoration:none;font-weight:600;"">Soporte por WhatsApp</a>");
            }

            var supportHtml = supportLinks.Count > 0
                ? $@"<p style=""margin:0 0 10px 0;font-size:13px;line-height:1.6;color:#64748B;"">¿Necesitas ayuda? Escríbenos a {string.Join(" &middot; ", supportLinks)}</p>"
                : string.Empty;

            var replyHint = !string.IsNullOrWhiteSpace(settings.ReplyToEmail)
                ? $"Puedes responder directamente a este correo o escribirnos a {Encode(settings.ReplyToEmail)}."
                : "Este es un mensaje automático transaccional. Por favor no respondas directamente a esta dirección.";

            return $@"<!DOCTYPE html>
<html lang=""es"">
<head>
    <meta charset=""utf-8"" />
    <meta name=""viewport"" content=""width=device-width, initial-scale=1.0"" />
    <meta http-equiv=""X-UA-Compatible"" content=""IE=edge"" />
    <title>{Encode(headline)} - {BrandName}</title>
</head>
<body style=""margin:0;padding:0;background-color:#F1F5F9;font-family:'Inter',-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;-webkit-font-smoothing:antialiased;color:#0F172A;"">
    <div style=""display:none;max-height:0;overflow:hidden;opacity:0;mso-hide:all;font-size:1px;line-height:1px;color:#F1F5F9;"">{Encode(preheader)}&nbsp;&zwnj;&nbsp;&zwnj;&nbsp;&zwnj;</div>
    <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""background-color:#F1F5F9;padding:32px 16px;"">
        <tr>
            <td align=""center"">
                <table role=""presentation"" width=""600"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""max-width:600px;width:100%;background-color:#FFFFFF;border-radius:18px;overflow:hidden;border:1px solid #E2E8F0;"">
                    <!-- Brand Header -->
                    <tr>
                        <td style=""background-color:#4F46E5;background-image:linear-gradient(135deg,#4F46E5 0%,#0EA5E9 58%,#14B8A6 100%);padding:28px 36px;"">
                            <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"">
                                <tr>
                                    <td>
                                        <span style=""display:inline-block;font-size:24px;font-weight:800;letter-spacing:-0.02em;color:#FFFFFF;"">{BrandName}</span>
                                        <p style=""margin:4px 0 0 0;font-size:13px;color:#E0E7FF;letter-spacing:0.01em;"">{BrandTagline}</p>
                                    </td>
                                </tr>
                            </table>
                        </td>
                    </tr>
                    <!-- Main Content -->
                    <tr>
                        <td style=""padding:34px 36px 28px 36px;"">
                            <div style=""margin:0 0 16px 0;"">
                                <span style=""display:inline-block;padding:6px 12px;border-radius:999px;background-color:{badgeBg};color:{badgeColor};font-size:11px;font-weight:700;letter-spacing:0.08em;text-transform:uppercase;"">{Encode(badgeText)}</span>
                            </div>
                            <h1 style=""margin:0 0 20px 0;font-size:24px;line-height:1.3;font-weight:800;color:#0F172A;letter-spacing:-0.02em;"">{Encode(headline)}</h1>
                            {bodyHtml}
                        </td>
                    </tr>
                    <!-- Footer -->
                    <tr>
                        <td style=""background-color:#F8FAFC;border-top:1px solid #E2E8F0;padding:24px 36px;text-align:center;"">
                            {supportHtml}
                            <p style=""margin:0 0 8px 0;font-size:12px;line-height:1.6;color:#94A3B8;"">{replyHint}</p>
                            <p style=""margin:0;font-size:12px;color:#94A3B8;"">&copy; {year} <strong style=""color:#64748B;"">{BrandName}</strong> &middot; Psicología online confidencial en Colombia</p>
                        </td>
                    </tr>
                </table>
            </td>
        </tr>
    </table>
</body>
</html>";
        }

        private static string RenderDetailsCard(string title, IReadOnlyList<(string Label, string Value)> rows)
        {
            var sb = new StringBuilder();
            sb.Append(@"
                <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""margin:0 0 24px 0;background-color:#F8FAFC;border:1px solid #E2E8F0;border-radius:12px;"">
                    <tr>
                        <td style=""padding:18px 22px;"">");
            sb.Append($@"<p style=""margin:0 0 12px 0;font-size:12px;font-weight:700;letter-spacing:0.07em;text-transform:uppercase;color:#64748B;"">{Encode(title)}</p>");
            sb.Append(@"<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"">");

            for (var i = 0; i < rows.Count; i++)
            {
                var (label, value) = rows[i];
                var borderStyle = i < rows.Count - 1 ? "border-bottom:1px solid #E2E8F0;" : string.Empty;
                sb.Append($@"
                    <tr>
                        <td style=""padding:9px 12px 9px 0;{borderStyle}font-size:13px;color:#64748B;width:40%;"">{Encode(label)}</td>
                        <td style=""padding:9px 0;{borderStyle}font-size:14px;font-weight:600;color:#0F172A;text-align:right;"">{Encode(value)}</td>
                    </tr>");
            }

            sb.Append(@"</table></td></tr></table>");
            return sb.ToString();
        }

        private static string RenderPrimaryButton(string label, string url, string backgroundColor)
        {
            var safeUrl = Encode(url);
            return $@"
                <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""margin:26px 0 22px 0;"">
                    <tr>
                        <td align=""center"">
                            <a href=""{safeUrl}"" target=""_blank"" rel=""noopener noreferrer"" style=""display:inline-block;background-color:{backgroundColor};color:#FFFFFF;font-size:15px;font-weight:700;text-decoration:none;padding:14px 30px;border-radius:12px;letter-spacing:0.01em;"">{Encode(label)}</a>
                        </td>
                    </tr>
                </table>";
        }

        private static string RenderFallbackUrl(string url)
        {
            var safeUrl = Encode(url);
            return $@"<p style=""margin:0 0 22px 0;font-size:12px;line-height:1.6;color:#64748B;text-align:center;word-break:break-all;"">Si el botón no funciona, copia y pega este enlace en tu navegador:<br/><a href=""{safeUrl}"" style=""color:#4F46E5;text-decoration:underline;"">{safeUrl}</a></p>";
        }

        private static string RenderCalloutBox(string title, string contentHtml, string bgColor, string borderColor, string textColor)
        {
            return $@"
                <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""margin:0;background-color:{bgColor};border-left:4px solid {borderColor};border-radius:10px;"">
                    <tr>
                        <td style=""padding:14px 18px;"">
                            <p style=""margin:0 0 6px 0;font-size:13px;font-weight:700;color:{textColor};"">{Encode(title)}</p>
                            <p style=""margin:0;font-size:13px;line-height:1.6;color:{textColor};"">{contentHtml}</p>
                        </td>
                    </tr>
                </table>";
        }

        private static string FormatFullName(string? firstName, string? lastName, string fallback)
        {
            var combined = $"{firstName} {lastName}".Trim();
            return string.IsNullOrWhiteSpace(combined) ? fallback : combined;
        }

        private static string FormatDateSpanish(DateTime dateTime)
        {
            var formatted = dateTime.ToString("dddd, dd 'de' MMMM 'de' yyyy", SpanishCulture);
            return string.IsNullOrEmpty(formatted)
                ? dateTime.ToString("dd/MM/yyyy")
                : char.ToUpper(formatted[0], SpanishCulture) + formatted.Substring(1);
        }

        private static string FormatTimeSpanish(DateTime dateTime)
        {
            return dateTime.ToString("HH:mm", SpanishCulture);
        }

        private static bool IsSafeHttpUrl(string? url)
        {
            return !string.IsNullOrWhiteSpace(url)
                && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed)
                && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps);
        }

        private static string Encode(string? value)
        {
            return WebUtility.HtmlEncode(value ?? string.Empty);
        }
    }
}
