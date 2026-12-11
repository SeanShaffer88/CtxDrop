using CtxDrop.Core;
using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
try { return await Cli.RunAsync(args.Length == 0 ? ["help"] : args, Console.Out, Console.Error, cancel.Token); }
catch (OperationCanceledException) { return 130; }
