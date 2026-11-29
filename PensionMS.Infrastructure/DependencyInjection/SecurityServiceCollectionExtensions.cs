using Microsoft.Extensions.DependencyInjection;
using PensionMS.Core.Interfaces;
using PensionMS.Infrastructure.Services.Security;

namespace PensionMS.Infrastructure.DependencyInjection;

public static class SecurityServiceCollectionExtensions
{
    public static IServiceCollection AddSecurityServices(this IServiceCollection services)
    {
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IEncryptionService, Aes256EncryptionService>();
        services.AddScoped<ICurrentUserContext, CurrentUserContext>();
        services.AddScoped<AuditActorContext>();
        services.AddScoped<IAuditActor>(sp => sp.GetRequiredService<AuditActorContext>());
        services.AddScoped<IVerifiedUserScope>(sp => sp.GetRequiredService<AuditActorContext>());
        services.AddScoped<IAttemptedUserScope>(sp => sp.GetRequiredService<AuditActorContext>());
        services.AddScoped<ISystemActorScope, SystemActorScope>();
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IComplianceService, ComplianceService>();
        services.AddScoped<IRiskScoringService, RiskScoringService>();
        services.AddScoped<IScopedPermissionResolver, ScopedPermissionResolver>();
        services.AddScoped<ISystemActorAccountResolver, SystemActorAccountResolver>();
        return services;
    }
}
