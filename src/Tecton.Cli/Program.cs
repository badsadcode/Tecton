using System.Text;
using Tecton.Cli;

Console.OutputEncoding = new UTF8Encoding(false);
return Cli.Run(args, Console.Out, Console.Error);
