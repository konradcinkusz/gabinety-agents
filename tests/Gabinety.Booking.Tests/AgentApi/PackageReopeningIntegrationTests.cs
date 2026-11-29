using Gabinety.Billing;
using Gabinety.Booking.Features.Payments;
using Gabinety.Booking.Features.Analytics;
using Gabinety.Booking.Persistence;
using Gabinety.Contracts.Booking;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using AccessStatus = Gabinety.Billing.AccessStatus;
using AgentTask = Gabinety.Booking.Features.AgentApi.AgentTask;
using AgentTaskStatus = Gabinety.Booking.Features.AgentApi.AgentTaskStatus;
using Gabinety.Contracts.Directory;

namespace Gabinety.Booking.Tests;

/// <summary>
/// ADR-0013, owner decision 2, on real PostgreSQL 17: the reopening takes the booking's row lock (<c>SELECT ... FOR UPDATE</c>), so a completion and the failure of the last task that run at the same
/// time, in two jobs, end in ONE state whatever the interleaving: an open (<c>Confirmed</c>) package with its unit back and no fee row. The ledger delete and the payout checks are the real SQL.
/// </summary>
[Trait("tier", "integration")]
public class PackageReopeningIntegrationTests : IAsyncLifetime
{
    PostgreSqlContainer pg = null!;
    CreateHost host = null!;
    readonly string Slug = "demo-agent-" + Guid.NewGuid().ToString("N")[..8];
    readonly Guid Offer = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        pg = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await pg.StartAsync();
        host = Reopen.Host(("Database:Provider", "PostgreSQL"), ("ConnectionStrings:bookingdb", pg.GetConnectionString()));
        host.CreateClient();
        await host.Services.GetRequiredService<MigrationState>().WaitForCompletionAsync(TimeSpan.FromSeconds(60));
    }

    public async Task DisposeAsync() { await host.DisposeAsync(); await pg.DisposeAsync(); }

    AccessDbContext NewDb() => new(new DbContextOptionsBuilder<AccessDbContext>().UseNpgsql(pg.GetConnectionString()).Options);

    [Fact]
    public async Task The_whole_path_reopens_the_package_and_it_completes_again()
    {
        var client = AgentApiFx.NewUser();
        var (package, tasks) = await Reopen.Ordered(host, client, Slug, Offer);
        Assert.Equal(1, await Reopen.Complete(host));
        await using (var db = NewDb())
        {
            var done = await db.Accesses.AsNoTracking().SingleAsync(b => b.Id == package);
            Assert.Equal((AccessStatus.Completed, true), (done.Status, done.EndedAt is not null));
        }

        await Reopen.FailAll(host, client);

        await using (var db = NewDb())
        {
            var b = await db.Accesses.AsNoTracking().SingleAsync(x => x.Id == package);
            Assert.Equal((AccessStatus.Confirmed, 0L, null), (b.Status, b.UnitsUsed, b.EndedAt));
            Assert.Equal(AgentTaskStatus.Failed, (await db.AgentTasks.AsNoTracking().SingleAsync(t => t.Id == tasks[0])).Status);
        }

        // the unit is usable and the next completion completes the package again
        Assert.True((await host.ClientFor(client).PostAsync($"/api/v1/bookings/{package}/tasks", TaskFx.Json(new { input = Reopen.Input }))).IsSuccessStatusCode);
        Assert.Equal(1, await Reopen.Complete(host));
        await using var after = NewDb();
        Assert.Equal(AccessStatus.Completed, (await after.Accesses.AsNoTracking().SingleAsync(b => b.Id == package)).Status);
    }

    [Fact]
    public async Task Two_completion_jobs_and_the_failure_of_the_last_task_at_once_end_with_an_open_package_in_every_interleaving()
    {
        for (var round = 0; round < 25; round++)
        {
            var client = AgentApiFx.NewUser();
            var package = await AgentApiFx.Package(host, client, Slug, PackageKind.Tasks, total: 1, used: 1, package: Offer);
            var now = host.Clock.GetUtcNow();
            await host.Seed(db => db.AgentTasks.Add(new AgentTask
            {
                Id = Guid.NewGuid(), AccessId = package, ClientUserId = client, AgentSlug = Slug, PackageId = Offer, Status = AgentTaskStatus.Running, InputText = Reopen.Input,
                Attempts = 3, CreatedAt = now.AddHours(-2), StartedAt = now.AddHours(-1), // on its last start and past the timeout: this run fails it
            }));

            // no exception from any of them: a lost lock race is a skip, never an error
            await Task.WhenAll(Task.Run(() => Reopen.Complete(host)), Task.Run(() => Reopen.Complete(host)), Task.Run(() => TaskFx.Job(host, client).RunOnceAsync(now, default)));

            await using var db = NewDb();
            var b = await db.Accesses.AsNoTracking().SingleAsync(x => x.Id == package);
            Assert.True((b.Status, b.UnitsUsed) == (AccessStatus.Confirmed, 0L), $"round {round}: {b.Status}, used {b.UnitsUsed}");
        }
    }
}
