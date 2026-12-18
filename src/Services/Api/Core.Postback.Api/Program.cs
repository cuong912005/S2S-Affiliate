using S2S.Core.Business.DependencyInjection;
using S2S.Infrastructure.DependencyInjection;
using S2S.Infrastructure.Logging;
using S2S.Infrastructure.Middleware;
using S2S.Security.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddS2SNLog(builder.Configuration, builder.Environment.EnvironmentName);

builder.Services.AddControllers();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins("http://localhost:5173", "http://127.0.0.1:5173")
            .AllowAnyHeader()
            .AllowAnyMethod());
});
builder.Services.AddOpenApi();
builder.Services.AddS2SInfrastructure(builder.Configuration);
builder.Services.AddS2SSecurity(builder.Configuration);
// Postback dùng cùng nghiệp vụ Core để ghi đơn, audit tích hợp và outbox theo một quy tắc.
builder.Services.AddCoreBusiness();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseS2SInfrastructure();
app.UseCors();
app.MapControllers();
// Trả trạng thái hoạt động của Postback API.
app.MapHealthChecks("/api/v1/system/health");

app.Run();
