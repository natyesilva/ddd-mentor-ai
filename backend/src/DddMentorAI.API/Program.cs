using DddMentorAI.Application.Interfaces.Persistence;
using DddMentorAI.Application.Interfaces.Queries;
using DddMentorAI.Application.Interfaces.Services;
using DddMentorAI.Application.Mentor;
using DddMentorAI.Application.Services;
using DddMentorAI.Domain.Repositories;
using DddMentorAI.Infrastructure.Data;
using DddMentorAI.Infrastructure.Identity;
using DddMentorAI.Infrastructure.Mentor;
using DddMentorAI.Infrastructure.Persistence;
using DddMentorAI.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "DddMentorAI API",
        Version = "v1",
        Description = "API for DddMentorAI - DDD Learning Platform with AI Chat"
    });

    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "Cole apenas o token JWT retornado pelo login (sem o prefixo 'Bearer').",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });

    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

// Configure DbContext with PostgreSQL
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

// Configure Identity
builder.Services.AddIdentity<AppUser, IdentityRole>(options =>
{
    // Password settings
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireUppercase = false;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequiredLength = 6;

    // User settings
    options.User.RequireUniqueEmail = true;

    // Sign in settings
    options.SignIn.RequireConfirmedEmail = true;
})
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders();

// Configure JWT Authentication
// A chave nunca fica no repositório: use user-secrets (dev) ou variável de ambiente Jwt__Key.
var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || Encoding.UTF8.GetByteCount(jwtKey) < 32)
{
    throw new InvalidOperationException(
        "Jwt:Key ausente ou com menos de 32 bytes. Configure com 'dotnet user-secrets set \"Jwt:Key\" \"<chave>\"' ou a variável Jwt__Key.");
}
var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "DddMentorAI";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "DddMentorAI";

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtIssuer,
        ValidAudience = jwtAudience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
    };
});

builder.Services.AddAuthorization();

// Register application services
builder.Services.AddScoped<IEmailSender, DevEmailSender>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());
builder.Services.AddScoped<IStudySessionRepository, StudySessionRepository>();
builder.Services.AddScoped<IStudySessionQueries, StudySessionQueries>();
builder.Services.AddScoped<IStudySessionService, StudySessionService>();

// Mentor de IA. A chave vem de user-secrets (Anthropic:ApiKey) ou da variável Anthropic__ApiKey.
// Sem chave a API sobe; o mentor responde como indisponível e a mensagem do usuário continua salva.
builder.Services.AddSingleton(builder.Configuration.GetSection(MentorOptions.SectionName).Get<MentorOptions>() ?? new MentorOptions());
builder.Services.AddSingleton(builder.Configuration.GetSection(AnthropicOptions.SectionName).Get<AnthropicOptions>() ?? new AnthropicOptions());
builder.Services.AddSingleton<IMentorAssistant, ClaudeMentorAssistant>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
