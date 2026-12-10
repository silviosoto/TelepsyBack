using Microsoft.Extensions.Configuration;
using Resend;
using System;
using System.Threading.Tasks;
using TelePsy.BLL.Interfaces;
using TelePsy.Domain.Entities;

namespace TelePsy.BLL.Services
{
    public class EmailService : IEmailService
    {
        private readonly IResend _resend;
        private readonly string _fromEmail;
        private readonly string _frontendUrl;

        public EmailService(IResend resend, IConfiguration configuration)
        {
            _resend = resend;
            _fromEmail = configuration["Resend:FromEmail"] ?? "onboarding@resend.dev";
            _frontendUrl = configuration["FrontendUrl"] ?? "http://localhost:3000";
        }

        public async Task SendAppointmentNotificationAsync(Appointment appointment)
        {
            if (appointment?.Psychologist?.Person?.User == null || string.IsNullOrWhiteSpace(appointment.Psychologist.Person.User.Email))
            {
                throw new ArgumentException("Psychologist user information is missing.");
            }

            var psychologistEmail = appointment.Psychologist.Person.User.Email;
            var psychologistName = $"{appointment.Psychologist.Person.FirstName} {appointment.Psychologist.Person.LastName}".Trim();
            var patientName = $"{appointment.Patient?.Person?.FirstName} {appointment.Patient?.Person?.LastName}".Trim();
            var appointmentDate = appointment.ScheduledTime.ToString("dd/MM/yyyy");
            var appointmentTime = appointment.ScheduledTime.ToString("HH:mm");
            var therapyName = appointment.Therapy?.Name ?? "Sesión General";

            var message = new EmailMessage();
            message.From = _fromEmail;
            message.To.Add(psychologistEmail);
            message.Subject = "Nueva Cita Reservada - TelePsy";
            message.HtmlBody = $@"
                <div style='font-family: sans-serif; max-width: 600px; margin: auto; padding: 20px; border: 1px solid #eee; border-radius: 10px;'>
                    <h2 style='color: #4A90E2;'>¡Hola, Dr. {psychologistName}!</h2>
                    <p>Tienes una nueva cita confirmada en TelePsy.</p>
                    <hr style='border: 0; border-top: 1px solid #eee; margin: 20px 0;'>
                    <p><strong>Paciente:</strong> {patientName}</p>
                    <p><strong>Tipo de Terapia:</strong> {therapyName}</p>
                    <p><strong>Fecha:</strong> {appointmentDate}</p>
                    <p><strong>Hora:</strong> {appointmentTime}</p>
                    <hr style='border: 0; border-top: 1px solid #eee; margin: 20px 0;'>
                    <p>Puedes ver los detalles en tu panel de control.</p>
                    <p style='color: #777; font-size: 12px;'>Este es un mensaje automático, por favor no respondas a este correo.</p>
                </div>";

            await _resend.EmailSendAsync(message);
        }

        public async Task SendWelcomeEmailAsync(User user, string firstName)
        {
            var portalUrl = _frontendUrl.TrimEnd('/');
            var message = new EmailMessage();
            message.From = _fromEmail;
            message.To.Add(user.Email);
            message.Subject = "¡Bienvenido a TelePsy! 💙";
            message.HtmlBody = $@"
                <div style='font-family: sans-serif; max-width: 600px; margin: auto; padding: 20px; border: 1px solid #eee; border-radius: 10px;'>
                    <h2 style='color: #4A90E2;'>¡Hola, {firstName}!</h2>
                    <p>Te damos la bienvenida a <strong>TelePsy</strong>, tu plataforma de confianza para el cuidado de la salud mental.</p>
                    <p>Estamos aquí para acompañarte en tu proceso y brindarte las mejores herramientas.</p>
                    <div style='text-align: center; margin: 30px 0;'>
                        <a href='{portalUrl}' style='background-color: #4A90E2; color: white; padding: 12px 25px; text-decoration: none; border-radius: 5px; font-weight: bold;'>Empezar ahora</a>
                    </div>
                    <hr style='border: 0; border-top: 1px solid #eee; margin: 20px 0;'>
                    <p style='color: #777; font-size: 12px;'>Este es un mensaje automático, por favor no respondas a este correo.</p>
                </div>";

            await _resend.EmailSendAsync(message);
        }

        public async Task SendPaymentConfirmationAsync(Appointment appointment)
        {
            if (appointment?.Patient?.Person?.User == null || string.IsNullOrWhiteSpace(appointment.Patient.Person.User.Email))
            {
                throw new ArgumentException("Patient user information is missing.");
            }

            var patientEmail = appointment.Patient.Person.User.Email;
            var patientName = appointment.Patient.Person.FirstName;
            var psychologistName = $"{appointment.Psychologist?.Person?.FirstName} {appointment.Psychologist?.Person?.LastName}".Trim();
            var appointmentDate = appointment.ScheduledTime.ToString("dd/MM/yyyy");
            var appointmentTime = appointment.ScheduledTime.ToString("HH:mm");
            var sessionLink = $"{_frontendUrl.TrimEnd('/')}/session/{appointment.Id}";
            var isPackageRedemption = appointment.SessionPackage != null && appointment.SessionPackage.UsedSessions > 1;
            var confirmationIntro = isPackageRedemption
                ? "Se ha descontado una sesión de tu paquete activo y tu cita ha sido confirmada."
                : "Tu pago ha sido procesado correctamente y tu cita ha sido confirmada.";

            var message = new EmailMessage();
            message.From = _fromEmail;
            message.To.Add(patientEmail);
            message.Subject = "¡Tu cita en TelePsy está confirmada! ✅";
            message.HtmlBody = $@"
                <div style='font-family: sans-serif; max-width: 600px; margin: auto; padding: 20px; border: 1px solid #eee; border-radius: 10px;'>
                    <h2 style='color: #4A90E2;'>¡Hola, {patientName}!</h2>
                    <p>{confirmationIntro}</p>
                    <hr style='border: 0; border-top: 1px solid #eee; margin: 20px 0;'>
                    <p><strong>Profesional:</strong> Dr. {psychologistName}</p>
                    <p><strong>Fecha:</strong> {appointmentDate}</p>
                    <p><strong>Hora:</strong> {appointmentTime}</p>
                    <div style='text-align: center; margin: 30px 0;'>
                        <p>Podrás unirte a la videollamada usando el siguiente enlace:</p>
                        <a href='{sessionLink}' style='background-color: #28a745; color: white; padding: 12px 25px; text-decoration: none; border-radius: 5px; font-weight: bold;'>Unirse a la sesión en TelePsy</a>
                    </div>
                    <hr style='border: 0; border-top: 1px solid #eee; margin: 20px 0;'>
                    <p style='color: #777; font-size: 12px;'>Recuerda estar en un lugar tranquilo y con buena conexión a internet.</p>
                </div>";

            await _resend.EmailSendAsync(message);
        }

        public async Task SendAppointmentChangeNotificationAsync(Appointment appointment, string reason, string role)
        {
            if (appointment == null)
            {
                throw new ArgumentNullException(nameof(appointment));
            }

            var notifyPsychologist = string.Equals(role, "Patient", StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, "Both", StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, "System", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(role);

            var notifyPatient = string.Equals(role, "Psychologist", StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, "Both", StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, "System", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(role);

            var appointmentDate = appointment.ScheduledTime.ToString("dd/MM/yyyy");
            var appointmentTime = appointment.ScheduledTime.ToString("HH:mm");
            var errors = new System.Collections.Generic.List<Exception>();

            if (notifyPsychologist)
            {
                var psychologistEmail = appointment.Psychologist?.Person?.User?.Email;
                if (!string.IsNullOrWhiteSpace(psychologistEmail))
                {
                    try
                    {
                        var psychologistName = $"Dr. {appointment.Psychologist?.Person?.LastName}".Trim();
                        var patientName = $"{appointment.Patient?.Person?.FirstName} {appointment.Patient?.Person?.LastName}".Trim();
                        await SendChangeEmailAsync(
                            psychologistEmail,
                            psychologistName,
                            "Cambio en una de tus citas - TelePsy",
                            "Actualización de Cita",
                            reason,
                            appointmentDate,
                            appointmentTime,
                            string.IsNullOrWhiteSpace(patientName) ? null : $"<strong>Paciente:</strong> {patientName}");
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
                        var patientName = appointment.Patient?.Person?.FirstName ?? "Paciente";
                        var psychologistName = $"{appointment.Psychologist?.Person?.FirstName} {appointment.Psychologist?.Person?.LastName}".Trim();
                        await SendChangeEmailAsync(
                            patientEmail,
                            patientName,
                            "Tu cita en TelePsy ha sido actualizada",
                            "Aviso de Cambio en tu Cita",
                            reason,
                            appointmentDate,
                            appointmentTime,
                            string.IsNullOrWhiteSpace(psychologistName) ? null : $"<strong>Profesional:</strong> Dr. {psychologistName}");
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
            string recipientEmail,
            string recipientName,
            string subject,
            string title,
            string reason,
            string appointmentDate,
            string appointmentTime,
            string? counterpartLine)
        {
            var counterpartHtml = string.IsNullOrWhiteSpace(counterpartLine)
                ? string.Empty
                : $"<p>{counterpartLine}</p>";

            var message = new EmailMessage();
            message.From = _fromEmail;
            message.To.Add(recipientEmail);
            message.Subject = subject;
            message.HtmlBody = $@"
                <div style='font-family: sans-serif; max-width: 600px; margin: auto; padding: 20px; border: 1px solid #eee; border-radius: 10px;'>
                    <h2 style='color: #e67e22;'>{title}</h2>
                    <p>Hola, {recipientName}, queremos informarte que se ha realizado un cambio en una cita programada.</p>
                    <hr style='border: 0; border-top: 1px solid #eee; margin: 20px 0;'>
                    {counterpartHtml}
                    <p><strong>Motivo/Acción:</strong> {reason}</p>
                    <p><strong>Nueva Fecha/Estado:</strong> {appointmentDate} a las {appointmentTime}</p>
                    <hr style='border: 0; border-top: 1px solid #eee; margin: 20px 0;'>
                    <p>Puedes verificar los detalles actualizados en tu perfil.</p>
                    <p style='color: #777; font-size: 12px;'>Si tienes alguna duda, por favor contáctanos.</p>
                </div>";

            await _resend.EmailSendAsync(message);
        }

        public async Task SendPasswordResetEmailAsync(User user, string resetLink)
        {
            var message = new EmailMessage();
            message.From = _fromEmail;
            message.To.Add(user.Email);
            message.Subject = "Restablece tu contraseña de TelePsy 🔒";
            message.HtmlBody = $@"
                <div style='font-family: sans-serif; max-width: 600px; margin: auto; padding: 20px; border: 1px solid #eee; border-radius: 10px;'>
                    <h2 style='color: #4A90E2;'>Restablece tu contraseña</h2>
                    <p>Hola, has solicitado restablecer tu contraseña en TelePsy.</p>
                    <p>Haz clic en el botón de abajo para elegir una nueva contraseña. Este enlace caducará en 2 horas.</p>
                    <div style='text-align: center; margin: 30px 0;'>
                        <a href='{resetLink}' style='background-color: #4A90E2; color: white; padding: 12px 25px; text-decoration: none; border-radius: 5px; font-weight: bold;'>Restablecer Contraseña</a>
                    </div>
                    <p>Si no solicitaste este cambio, puedes ignorar este correo de forma segura.</p>
                    <hr style='border: 0; border-top: 1px solid #eee; margin: 20px 0;'>
                    <p style='color: #777; font-size: 11px;'>Para tu seguridad, nunca compartas este enlace con nadie.</p>
                </div>";

            await _resend.EmailSendAsync(message);
        }
    }
}
