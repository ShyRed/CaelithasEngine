namespace CaelithasEngine.Cook;

internal static class Program
{
    public static int Main(string[] args) => CookCommand.Run(args, ImporterSet.CreateDefault(), Console.Out);
}
