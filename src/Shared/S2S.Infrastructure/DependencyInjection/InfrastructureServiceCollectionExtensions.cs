using Confluent.Kafka;
using Dapper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.Health;
using S2S.Infrastructure.Kafka;
using S2S.Infrastructure.Logging;
using S2S.Infrastructure.Options;
using S2S.Infrastructure.Redis;
using StackExchange.Redis;
using S2S.Infrastructure.ObjectStorage;

namespace S2S.Infrastructure.DependencyInjection;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddS2SInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
        SqlMapper.AddTypeHandler(new DateOnlyTypeHandler());

        var options = new InfrastructureOptions
        {
            CoreDatabaseConnectionString = configuration.GetConnectionString("CoreDatabase"),
            RedisConnectionString = configuration.GetConnectionString("Redis"),
            KafkaBootstrapServers = configuration["Kafka:BootstrapServers"]
        };

        services.AddSingleton(options);

        if (!string.IsNullOrWhiteSpace(options.CoreDatabaseConnectionString))
        {
            services.AddSingleton<IDbConnectionFactory>(_ => new NpgsqlConnectionFactory(options.CoreDatabaseConnectionString));
            services.AddScoped<IDbExecutor, DapperDbExecutor>();
            services.AddScoped<IUnitOfWorkFactory, UnitOfWorkFactory>();
        }

        if (!string.IsNullOrWhiteSpace(options.RedisConnectionString))
        {
            services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(options.RedisConnectionString));
            services.AddSingleton<IRedisCacheService, RedisCacheService>();
        }

        if (!string.IsNullOrWhiteSpace(options.KafkaBootstrapServers))
        {
            services.AddSingleton<IProducer<string, string>>(_ =>
            {
                var producerConfig = new ProducerConfig
                {
                    BootstrapServers = options.KafkaBootstrapServers,
                    Acks = Acks.All
                };

                return new ProducerBuilder<string, string>(KafkaSecurityConfig.Apply(producerConfig, configuration)).Build();
            });

            services.AddSingleton<IEventPublisher, KafkaEventPublisher>();
        }

        services.AddS2SHealthChecks();
        services.AddSingleton<IObjectStorage, FileObjectStorage>();
        services.AddS2SLogService();
        return services;
    }
}
