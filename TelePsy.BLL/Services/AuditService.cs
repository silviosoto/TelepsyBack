using Microsoft.AspNetCore.Http;
using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using TelePsy.BLL.Interfaces;
using TelePsy.DAL.Repositories;
using TelePsy.Domain.Entities;

namespace TelePsy.BLL.Services
{
    public class AuditService : IAuditService
    {
        private const int MaxIpLength = 45;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IHttpContextAccessor? _httpContextAccessor;

        public AuditService(IUnitOfWork unitOfWork, IHttpContextAccessor? httpContextAccessor = null)
        {
            _unitOfWork = unitOfWork;
            _httpContextAccessor = httpContextAccessor;
        }

        public async Task LogAsync(string userId, string action, string entityName, string entityId, string details)
        {
            var log = new AuditLog
            {
                UserId = userId,
                Action = action,
                EntityName = entityName,
                EntityId = entityId,
                Details = details,
                Timestamp = DateTime.UtcNow,
                IPAddress = ResolveClientIpAddress()
            };

            await _unitOfWork.Repository<AuditLog>().AddAsync(log);
            await _unitOfWork.CompleteAsync();
        }

        private string ResolveClientIpAddress()
        {
            var httpContext = _httpContextAccessor?.HttpContext;
            if (httpContext == null)
            {
                return "Unknown";
            }

            var forwardedFor = httpContext.Request.Headers["X-Forwarded-For"].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(forwardedFor))
            {
                var firstIp = forwardedFor
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .FirstOrDefault();

                if (!string.IsNullOrWhiteSpace(firstIp))
                {
                    if (IPAddress.TryParse(firstIp, out var parsedForwarded))
                    {
                        return NormalizeIp(parsedForwarded);
                    }

                    return firstIp.Length <= MaxIpLength ? firstIp : firstIp[..MaxIpLength];
                }
            }

            var remoteIp = httpContext.Connection.RemoteIpAddress;
            return remoteIp != null ? NormalizeIp(remoteIp) : "Unknown";
        }

        private static string NormalizeIp(IPAddress ipAddress)
        {
            var normalized = ipAddress.IsIPv4MappedToIPv6
                ? ipAddress.MapToIPv4().ToString()
                : ipAddress.ToString();

            return normalized.Length <= MaxIpLength ? normalized : normalized[..MaxIpLength];
        }
    }
}
