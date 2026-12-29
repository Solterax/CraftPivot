using CraftPivot;
using static CraftPivot.Move;

static class BuffChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var gate = new AutoGate();
        State start = new(1, 0, 0, 80, 700, Special: new(5, true, true, true));
        var spent = start.Special with { Stock = 4 };
        foreach (var (move, applied) in new (Move, State)[]
        {
            (Innovation, start with { Inn = 4 }), (Strides, start with { GS = 3 }),
            (Veneration, start with { Ven = 4 }), (Waste, start with { Waste = 4 }),
            (WasteII, start with { Waste = 8 }), (Muscle, start with { MM = 5 }),
            (Manipulation, start with { Manip = 8 }), (Perfection, start with { Free = true }),
            (Steady, start with { Steady = 3 })
        })
        {
            var next = applied with { Step = 2 };
            void Send() { gate.Start(1, 0); gate.Sent(move, 0, start); }
            Send();
            check(gate.Ready(next, 1, move), $"{move} no extra delay");
            Send();
            check(!gate.Ready(applied, 7800, move) && gate.Waiting && gate.Ready(next, 9000, move),
                $"{move} status before step");
            Send();
            check(!gate.Ready(start with { Step = 2 }, 7950) && gate.Waiting && gate.Ready(next, 9000, move),
                $"{move} step before status");
            Send();
            check(gate.Ready(next, 8500, move), $"{move} completed on late poll");
            Send();
            check(!gate.Ready(start, 8100) && !gate.Running && gate.Message.Contains(Solver.Name(move)),
                $"{move} no confirmation");
            Send();
            check(!gate.Ready(next with { Step = 3 }, 300, move) && !gate.Running, $"{move} skip stops");
        }
        foreach (var (move, applied) in new (Move, State)[]
        {
            (Miracle, start with { MiracleActive = true }),
            (FinalAppraisal, start with { Appraisal = 7 }),
            (HeartAndSoul, start with { Heart = true }),
            (QuickInnovation, start with { Inn = 1 }),
            (CarefulObservation, start)
        })
        {
            bool paid = Specialist.CostsItem(move);
            var done = paid ? applied with { Special = spent } : applied;
            void Send() { gate.Start(1, 0); gate.Sent(move, 0, start); }
            Send();
            check(!gate.Ready(start, 10) && gate.Ready(done, 8500), $"{move} confirmed on same step");
            Send();
            check(!gate.Ready(done with { Step = 2 }, 10) && !gate.Running, $"{move} unexpected step");
            Send();
            check(!gate.Ready(start, 8200) && !gate.Running, $"{move} missing confirmation");
            if (!paid || move == CarefulObservation) continue;
            Send();
            check(!gate.Ready(applied, 7900) && gate.Ready(done, 8600), $"{move} late inventory");
            Send();
            check(!gate.Ready(start with { Special = spent }, 7900) && gate.Ready(done, 8600), $"{move} late status");
            Send();
            check(!gate.Ready(applied, 500) && !gate.Ready(applied, 8300) &&
                !gate.Running && gate.Message.Contains("delineation"), $"{move} missing stock change");
        }
        gate.Start(1, 0);
        gate.Sent(Innovation, 0, start with { Inn = 1, Condition = Condition.Primed });
        check(!gate.Ready(start with { Step = 2, Inn = 1 }, 100) &&
            gate.Ready(start with { Step = 2, Inn = 6 }, 200), "refresh waits for Primed duration");
        gate.Start(1, 0);
        gate.Sent(WasteII, 0, start with { Waste = 1 }, waste: Waste);
        check(!gate.Ready(start with { Step = 2, Waste = 1 }, 100, Waste) &&
            gate.Ready(start with { Step = 2, Waste = 10 }, 200, WasteII), "Waste Not cannot confirm Waste Not II");
    }
}
