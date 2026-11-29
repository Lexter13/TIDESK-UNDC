using System;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Tidesk.Application.Interfaces;
using Tidesk.Domain.Constants;
using Tidesk.Domain.Entities;
using Tidesk.Infrastructure.Persistence;
using Tidesk.Infrastructure.Services;

var builder = WebApplication.CreateBuilder(args);

// 1. Persistencia Relacional en PostgreSQL 18 con Entity Framework Core 10
var connectionString = builder.Configuration.GetConnectionString("PostgreSqlConnection");
builder.Services.AddDbContext<TideskDbContext>(options =>
    options.UseNpgsql(connectionString, npgsql =>
    {
        npgsql.EnableRetryOnFailure(maxRetryCount: 3);
    }));

// 2. Autenticación Segura con ASP.NET Core Identity (Hashing PBKDF2/Bcrypt + Bloqueo Fuerza Bruta)
builder.Services
    .AddIdentity<ApplicationUser, ApplicationRole>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.SignIn.RequireConfirmedEmail = true;

        options.Password.RequiredLength = 10;
        options.Password.RequireDigit = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireNonAlphanumeric = false;

        // Protección contra fuerza bruta
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<TideskDbContext>()
    .AddDefaultTokenProviders();

// 3. Gestión Segura de Sesiones mediante Cookie HttpOnly + SameSite (Prohibido guardar tokens en localStorage — Sección 11)
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "TIDESK.AuthSession";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromHours(2);
    options.SlidingExpiration = true;
    options.Events = new CookieAuthenticationEvents
    {
        OnRedirectToLogin = ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return System.Threading.Tasks.Task.CompletedTask;
        },
        OnRedirectToAccessDenied = ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return System.Threading.Tasks.Task.CompletedTask;
        }
    };
});

// 4. Políticas de Autorización Basadas en Roles y Mínimo Privilegio (Sección 4 y 11)
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("SolicitanteOnly", policy =>
        policy.RequireAuthenticatedUser().RequireRole(SecurityConstants.RoleSolicitante));

    options.AddPolicy("SupportPanel", policy =>
        policy.RequireAuthenticatedUser().RequireRole(
            SecurityConstants.RoleAdminGeneral,
            SecurityConstants.RoleJefePracticas));

    options.AddPolicy("JustinoAdminOnly", policy =>
        policy.RequireAuthenticatedUser().RequireRole(SecurityConstants.RoleAdminGeneral));
});

// 5. Protección CSRF Antiforgery para la SPA Angular
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-XSRF-TOKEN";
    options.Cookie.Name = "TIDESK.XSRF";
    options.Cookie.HttpOnly = false;
    options.Cookie.SameSite = SameSiteMode.Strict;
});

// 6. Limitación de peticiones (Rate Limiting) contra fuerza bruta en endpoints sensibles
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("AuthBruteForcePolicy", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "local",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

// 7. CORS estricto hacia el origen del Frontend Angular
var frontendOrigin = builder.Configuration["InstitutionalSettings:FrontendOrigin"] ?? "http://localhost:4200";
builder.Services.AddCors(options =>
{
    options.AddPolicy("TideskFrontendCors", policy =>
    {
        policy.WithOrigins(frontendOrigin)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

// 8. Registro de Servicios del Monolito Modular
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddScoped<IPermissionService, PermissionService>();
builder.Services.AddScoped<ITicketService, TicketService>();
builder.Services.AddScoped<IEvidenceService, EvidenceService>();

builder.Services.AddControllers();

var app = builder.Build();

// Cabeceras HTTP de seguridad (OWASP)
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; font-src 'self' https://fonts.gstatic.com data:; script-src 'self'; frame-ancestors 'none';";
    await next();
});

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseStaticFiles();
app.UseRouting();
app.UseCors("TideskFrontendCors");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapFallbackToFile("index.html");

app.Run();
