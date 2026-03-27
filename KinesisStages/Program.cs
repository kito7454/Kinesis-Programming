using System;
using System.Linq;
using BSC_Console_net_managed;

namespace BSC_Console_net_managed
{
    internal static class Program
    {
        private static void ShowHelp()
        {
            Console.WriteLine(
                @"Usage:
  BSC_Console_net_managed <serial> [<ch> <pos> [<vel>]] ...

  <serial>                 Device serial number (e.g. 70000123)
  <ch>                     Channel number (1‑3). Repeat the trio for each
                           channel you want to move.
  <pos>                    Target absolute position (device units).
  <vel>                    Optional max velocity (device units/s).

Example:
  BSC_Console_net_managed 70000123 1 0.0 1.5 2 10.0 2.0 3 -5.0
");
        }

        private static int cmd(string[] args)
        {


            try
            {
                if (args.Length < 1 || args.Contains("-h") || args.Contains("--help"))
                {
                    ShowHelp();
                    return 0;
                }

                // First argument = serial number
                var serial = args[0];

                // The rest are channel/position/velocity triples
                var triples = args.Skip(1).ToArray();
                if (triples.Length % 2 != 0 && triples.Length % 3 != 0)
                {
                    Console.WriteLine("Invalid argument count – must be channel/pos[/vel] triples.");
                    ShowHelp();
                    return 1;
                }

                // Parse the triples into a simple struct
                var moves = triples
                    .Select((s, i) => new { s, i })
                    .GroupBy(x => x.i / 2) // each pair (ch, pos) or triple (ch,pos,vel)
                    .Select(g =>
                    {
                        int channel = int.Parse(g.ElementAt(0).s);
                        decimal pos = decimal.Parse(g.ElementAt(1).s);
                        decimal? vel = g.Count() > 2 ? decimal.Parse(g.ElementAt(2).s) : null;
                        return (Channel: channel, Position: pos, Velocity: vel);
                    })
                    .ToList();

                using var ctrl = new BenchtopStepperMotorController(serial);

                // Start polling once – it stays active for the whole session
                ctrl.StartPolling();

                // Home every channel we plan to use (optional but recommended)
                var distinctChannels = moves.Select(m => m.Channel).Distinct();
                foreach (var ch in distinctChannels)
                    ctrl.HomeChannel(ch);

                // Execute moves
                foreach (var mv in moves)
                {
                    Console.WriteLine($"Moving channel {mv.Channel} to {mv.Position} (vel {mv.Velocity?.ToString() ?? "current"})");
                    ctrl.MoveTo(mv.Channel, mv.Position, mv.Velocity);
                }

                // Display final positions
                Console.WriteLine("\nFinal positions:");
                foreach (var ch in distinctChannels)
                {
                    Console.WriteLine($"  Channel {ch}: {ctrl.GetPosition(ch)}");
                }

                // Clean shutdown
                ctrl.StopPolling();
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Fatal error: {ex.Message}");
                Console.WriteLine(ex);
                return 1;
            }
        }
    }
}