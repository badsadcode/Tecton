using System.Globalization;
using System.Text;
using Tecton.Cli;

// numbers the same on every PC (5.7 m, and "1.5,2" not "1,5,2"), as the commands read them
CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = new UTF8Encoding(false);
return Cli.Run(args, Console.Out, Console.Error);
