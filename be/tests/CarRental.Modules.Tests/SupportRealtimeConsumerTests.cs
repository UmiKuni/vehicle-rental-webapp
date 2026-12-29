using CarRental.Modules.Support.Contracts.Events;
using CarRental.Modules.Support.EventHandlers;
using CarRental.Modules.Support.Hubs;
using Microsoft.AspNetCore.SignalR;
using Xunit;

namespace CarRental.Modules.Tests;

public class SupportRealtimeConsumerTests
{
    [Fact]
    public async Task Consume_MessageAdded_NotifiesReporterCounterpartyAndAdmins()
    {
        var reporterId = Guid.NewGuid();
        var counterpartyId = Guid.NewGuid();
        var reporter = CreateClientProxy();
        var counterparty = CreateClientProxy();
        var admins = CreateClientProxy();
        var clients = new Mock<IHubClients>();
        clients.Setup(item => item.Group(SupportHub.UserGroup(reporterId))).Returns(reporter.Object);
        clients.Setup(item => item.Group(SupportHub.UserGroup(counterpartyId))).Returns(counterparty.Object);
        clients.Setup(item => item.Group(SupportHub.AdminGroup)).Returns(admins.Object);

        var hubContext = new Mock<IHubContext<SupportHub>>();
        hubContext.SetupGet(item => item.Clients).Returns(clients.Object);

        var consumer = new TicketMessageRealtimeConsumer(hubContext.Object);
        await consumer.Consume(new TicketMessageAdded(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            Guid.NewGuid(),
            reporterId,
            counterpartyId));

        VerifyNotification(reporter);
        VerifyNotification(counterparty);
        VerifyNotification(admins);
    }

    private static Mock<IClientProxy> CreateClientProxy()
    {
        var client = new Mock<IClientProxy>();
        client.Setup(item => item.SendCoreAsync(
                "SupportTicketUpdated",
                It.IsAny<object?[]>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return client;
    }

    private static void VerifyNotification(Mock<IClientProxy> client) =>
        client.Verify(item => item.SendCoreAsync(
            "SupportTicketUpdated",
            It.IsAny<object?[]>(),
            It.IsAny<CancellationToken>()), Times.Once);
}
