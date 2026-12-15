using Azure.Identity;
using Azure.Messaging.ServiceBus;
using LedgerSudoku.Core.Daily;

namespace LedgerSudoku.Api.Messaging;

public static class MessagingRegistration
{
    public const string ProviderKey = "Messaging:Provider";
    public const string DevFakeProvider = "DevFake";
    public const string ServiceBusProvider = "ServiceBus";
    public const string NamespaceKey = "ServiceBus:FullyQualifiedNamespace";
    public const string ConnectionStringKey = "ServiceBus:ConnectionString";
    public const string QueueNameKey = "ServiceBus:QueueName";
    public const string DefaultQueueName = "game-results";

    public static IServiceCollection AddLedgerMessaging(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddScoped<GameResultProcessor>();

        string? provider = configuration[ProviderKey];
        if (string.Equals(provider, DevFakeProvider, StringComparison.OrdinalIgnoreCase))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException(
                    $"'{ProviderKey}' value '{DevFakeProvider}' is only permitted in Development (current environment: '{environment.EnvironmentName}').");
            }

            services.AddSingleton<IResultPublisher, DevFakeResultPublisher>();
            return services;
        }

        if (string.Equals(provider, ServiceBusProvider, StringComparison.OrdinalIgnoreCase))
        {
            string? fqns = configuration[NamespaceKey];
            string? connectionString = configuration[ConnectionStringKey];
            bool hasNamespace = !string.IsNullOrWhiteSpace(fqns);
            bool hasConnectionString = !string.IsNullOrWhiteSpace(connectionString);

            if (hasNamespace == hasConnectionString)
            {
                string message = hasNamespace
                    ? $"Both '{NamespaceKey}' and '{ConnectionStringKey}' are configured; specify exactly one."
                    : $"Neither '{NamespaceKey}' nor '{ConnectionStringKey}' is configured; specify exactly one.";
                throw new InvalidOperationException(message);
            }

            string queueName = string.IsNullOrWhiteSpace(configuration[QueueNameKey])
                ? DefaultQueueName
                : configuration[QueueNameKey]!.Trim();

            ServiceBusClient client = hasNamespace
                ? new ServiceBusClient(fqns!.Trim(), new DefaultAzureCredential())
                : new ServiceBusClient(connectionString!.Trim());

            ServiceBusSender sender = client.CreateSender(queueName);

            services.AddSingleton(client);
            services.AddSingleton(sender);
            services.AddSingleton<IResultPublisher, ServiceBusResultPublisher>();
            return services;
        }

        throw new InvalidOperationException(
            $"Unsupported or missing '{ProviderKey}' value '{provider ?? "<null>"}'. Expected '{DevFakeProvider}' (Development only) or '{ServiceBusProvider}'.");
    }
}
