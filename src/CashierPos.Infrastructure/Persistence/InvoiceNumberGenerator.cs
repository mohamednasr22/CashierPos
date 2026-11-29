using CashierPos.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Infrastructure.Persistence;

/// <summary>
/// Atomic per-terminal counter in SQL Server. Runs on the same connection and transaction as the sale,
/// so a rolled-back sale also rolls back its number (no gaps from failed checkouts).
/// </summary>
public sealed class InvoiceNumberGenerator(PosDbContext db) : IInvoiceNumberGenerator
{
    public async Task<string> NextAsync(string terminalCode, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var next = await db.Database
                .SqlQuery<long>($"UPDATE [InvoiceSequences] SET [LastNumber] = [LastNumber] + 1 OUTPUT inserted.[LastNumber] AS [Value] WHERE [TerminalCode] = {terminalCode}")
                .ToListAsync(ct);

            if (next.Count > 0) return $"{terminalCode}-{next[0]:D6}";

            await db.Database.ExecuteSqlAsync(
                $"IF NOT EXISTS (SELECT 1 FROM [InvoiceSequences] WITH (UPDLOCK, HOLDLOCK) WHERE [TerminalCode] = {terminalCode}) INSERT INTO [InvoiceSequences] ([TerminalCode], [LastNumber]) VALUES ({terminalCode}, 0)",
                ct);
        }
        throw new InvalidOperationException($"Could not allocate an invoice number for terminal {terminalCode}.");
    }
}
