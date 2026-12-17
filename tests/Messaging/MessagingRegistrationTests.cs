using Azure.Messaging.ServiceBus;
using LedgerSudoku.Api.Messaging;
using LedgerSudoku.Core.Daily;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace LedgerSudoku.Tests.Messaging;

public sealed class MessagingRegistrationTests
{
    private const string DummyConnectionString =
        "Endpoint=sb://localhost/;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;";

    [Fact]
    public void AddLedgerMessaging_DevFakeInDevelopment_RegistersDevFakePublisherAndScopedProcessor()
    {
        var services = new ServiceCollection();
        IConfiguration config = BuildConfig(new Dictionary<string, string?>
        {
            [MessagingRegistration.ProviderKey] = MessagingRegistration.DevFakeProvider
        });

        services.AddLedgerMessaging(config, new StubHostEnvironment(Environments.Development));

        Assert.Contains(
            services,
            d => d.ServiceType == typeof(IResultPublisher)
                && d.ImplementationType == typeof(DevFakeResultPublisher)
                && d.Lifetime == ServiceLifetime.Singleton);
        Assert.Contains(
            services,
            d => d.ServiceType == typeof(GameResultProcessor)
                && d.Lifetime == ServiceLifetime.Scoped);
    }

    [Fact]
    public void AddLedgerMessaging_DevFakeInProduction_ThrowsInvalidOperationException()
    {
        var services = new ServiceCollection();
        IConfiguration config = BuildConfig(new Dictionary<string, string?>
        {
            [MessagingRegistration.ProviderKey] = MessagingRegistration.DevFakeProvider
        });

        var ex = Assert.Throws<InvalidOperationException>(() =>
            services.AddLedgerMessaging(config, new StubHostEnvironment(Environments.Production)));

        Assert.Contains(MessagingRegistration.DevFakeProvider, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddLedgerMessaging_ServiceBusWithNeitherSetting_ThrowsNamingBothKeys()
    {
        var services = new ServiceCollection();
        IConfiguration config = BuildConfig(new Dictionary<string, string?>
        {
            [MessagingRegistration.ProviderKey] = MessagingRegistration.ServiceBusProvider
        });

        var ex = Assert.Throws<InvalidOperationException>(() =>
            services.AddLedgerMessaging(config, new StubHostEnvironment(Environments.Production)));

        Assert.Contains(MessagingRegistration.NamespaceKey, ex.Message, StringComparison.Ordinal);
        Assert.Contains(MessagingRegistration.ConnectionStringKey, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddLedgerMessaging_ServiceBusWithBothSettings_ThrowsNamingBothKeys()
    {
        var services = new ServiceCollection();
        IConfiguration config = BuildConfig(new Dictionary<string, string?>
        {
            [MessagingRegistration.ProviderKey] = MessagingRegistration.ServiceBusProvider,
            [MessagingRegistration.NamespaceKey] = "ledgersudoku.servicebus.windows.net",
            [MessagingRegistration.ConnectionStringKey] = DummyConnectionString
        });

        var ex = Assert.Throws<InvalidOperationException>(() =>
            services.AddLedgerMessaging(config, new StubHostEnvironment(Environments.Production)));

        Assert.Contains(MessagingRegistration.NamespaceKey, ex.Message, StringComparison.Ordinal);
        Assert.Contains(MessagingRegistration.ConnectionStringKey, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddLedgerMessaging_ServiceBusWithNamespace_RegistersSingletonsWithDefaultQueueName()
    {
        var services = new ServiceCollection();
        IConfiguration config = BuildConfig(new Dictionary<string, string?>
        {
            [MessagingRegistration.ProviderKey] = MessagingRegistration.ServiceBusProvider,
            [MessagingRegistration.NamespaceKey] = "ledgersudoku.servicebus.windows.net"
        });

        services.AddLedgerMessaging(config, new StubHostEnvironment(Environments.Production));

        ServiceDescriptor senderDescriptor = Assert.Single(services, d => d.ServiceType == typeof(ServiceBusSender));
        var sender = Assert.IsType<ServiceBusSender>(senderDescriptor.ImplementationInstance);
        Assert.Equal(MessagingRegistration.DefaultQueueName, sender.EntityPath);

        Assert.Contains(
            services,
            d => d.ServiceType == typeof(IResultPublisher)
                && d.ImplementationType == typeof(ServiceBusResultPublisher));
    }

    [Fact]
    public void AddLedgerMessaging_ServiceBusWithConnectionStringAndCustomQueue_RegistersSingletons()
    {
        var services = new ServiceCollection();
        IConfiguration config = BuildConfig(new Dictionary<string, string?>
        {
            [MessagingRegistration.ProviderKey] = MessagingRegistration.ServiceBusProvider,
            [MessagingRegistration.ConnectionStringKey] = DummyConnectionString,
            [MessagingRegistration.QueueNameKey] = "custom-results"
        });

        services.AddLedgerMessaging(config, new StubHostEnvironment(Environments.Development));

        ServiceDescriptor senderDescriptor = Assert.Single(services, d => d.ServiceType == typeof(ServiceBusSender));
        var sender = Assert.IsType<ServiceBusSender>(senderDescriptor.ImplementationInstance);
        Assert.Equal("custom-results", sender.EntityPath);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("RabbitMQ")]
    public void AddLedgerMessaging_MissingOrUnknownProvider_ThrowsInvalidOperationException(string? provider)
    {
        var services = new ServiceCollection();
        IConfiguration config = BuildConfig(new Dictionary<string, string?>
        {
            [MessagingRegistration.ProviderKey] = provider
        });

        var ex = Assert.Throws<InvalidOperationException>(() =>
            services.AddLedgerMessaging(config, new StubHostEnvironment(Environments.Development)));

        Assert.Contains(MessagingRegistration.ProviderKey, ex.Message, StringComparison.Ordinal);
    }

    private static IConfiguration BuildConfig(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "LedgerSudoku.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
