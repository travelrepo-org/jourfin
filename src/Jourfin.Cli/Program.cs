using System.Text;
using NodaTime;

namespace Jourfin.Cli;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };
        try
        {
            return await new Cli(Console.Out, Console.Error, SystemClock.Instance).RunAsync(args, cancel.Token);
        }
        catch (OperationCanceledException)
        {
            return 130;
        }
    }
}
