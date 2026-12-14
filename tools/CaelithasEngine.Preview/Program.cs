namespace CaelithasEngine.Preview;

internal static class Program
{
    public static int Main(string[] args) => PreviewCommand.Run(args, PreviewCatalog.Create(), Console.Out, Console.Error);
}
