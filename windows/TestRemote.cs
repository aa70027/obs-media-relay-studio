using System;
using System.Threading;
using Zrmm;

internal static class TestRemote
{
    private static int Main(string[] args)
    {
        var engine = new Engine(new Settings {Server = args[0], Token = args[1]});
        try
        {
            engine.PollCommand().GetAwaiter().GetResult();
            Console.WriteLine("READY");
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                var command = engine.PollCommand().GetAwaiter().GetResult();
                if (command != null)
                {
                    if (command.action != "start") throw new Exception("Unexpected command");
                    command.ok = true;
                    command.message = "test acknowledgment";
                    command.Save();
                    if (RemoteCommand.Load().id != command.id) throw new Exception("Command receipt lost");
                    engine.AcknowledgeCommand(command).GetAwaiter().GetResult();
                    if (engine.PollCommand().GetAwaiter().GetResult() != null) throw new Exception("Command repeated after ACK");
                    Console.WriteLine("PASS: Windows remote poll, durable receipt and acknowledgment.");
                    return 0;
                }
                Thread.Sleep(200);
            }
            throw new Exception("No remote command received");
        }
        finally { engine.Shutdown(); }
    }
}
