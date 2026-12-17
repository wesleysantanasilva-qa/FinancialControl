using System.Security.Claims;
using FinancialControl.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddAuthorization();
builder.Services
    .AddIdentityApiEndpoints<IdentityUser>(o => o.User.RequireUniqueEmail = true)
    .AddEntityFrameworkStores<AppDbContext>();

var app = builder.Build();

app.MapGroup("/auth").MapIdentityApi<IdentityUser>();
app.MapPost("/auth/logout", async (SignInManager<IdentityUser> signIn) =>
{
    await signIn.SignOutAsync();
    return Results.NoContent();
});
app.MapGet("/me", (ClaimsPrincipal user) => new { email = user.Identity!.Name })
   .RequireAuthorization();

app.Run();