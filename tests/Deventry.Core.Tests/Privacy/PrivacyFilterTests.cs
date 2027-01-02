using System.Diagnostics;
using System.Text;
using Deventry.Core.Privacy;

namespace Deventry.Core.Tests.Privacy;

/// <summary>What Privacy mode hides in a text (DESIGN.md §3, "Privacy mode"). Every system's paths are read on every system.</summary>
public class PrivacyFilterTests
{
    private static readonly PrivacyFilter Windows = new(@"C:\Users\samdoe", ["samdoe", "ATLAS-PC", "octosam"], [@"D:\My Games\Night Owl", @"C:\Users\samdoe\src\Orbit"]);
    private static readonly PrivacyFilter Mac = new("/Users/samdoe", ["samdoe"], ["/code/Night Owl", "/Users/samdoe/src/Orbit"]);

    [Theory]
    // A file keeps its name, whichever way its path is written.
    [InlineData(@"C:\Users\samdoe\src\Orbit\Player.cs", @"•••••\Player.cs")]
    [InlineData("C:/Users/samdoe/src/Orbit/Player.cs", "•••••/Player.cs")]
    [InlineData(@"{""file_path"":""C:\\Users\\samdoe\\Player.cs""}", @"{""file_path"":""•••••\\Player.cs""}")]
    [InlineData("/c/Users/samdoe/src/Player.cs", "•••••/Player.cs")]
    [InlineData("/mnt/c/Users/samdoe/src/Player.cs", "•••••/Player.cs")]
    [InlineData("file:///C:/Users/samdoe/a.html", "file:///•••••/a.html")]
    [InlineData(@"\\nas01\projects\orbit\a.txt", @"•••••\a.txt")]
    [InlineData("~/src/Orbit/Player.cs", "•••••/Player.cs")]
    // Another drive's or person's folders are no one's business either.
    [InlineData(@"E:\Clients\Acme\plan.docx", @"•••••\plan.docx")]
    // Names with spaces in them.
    [InlineData(@"C:\Program Files (x86)\Steam\steam.exe", @"•••••\steam.exe")]
    [InlineData(@"D:\My Games\Night Owl\Assets\Player.cs", @"•••••\Player.cs")]
    [InlineData("D:/My Games/Night Owl/Assets/Player.cs", "•••••/Player.cs")]
    [InlineData("file:///D:/My Games/Night Owl/Assets/Player.cs", "file:///•••••/Player.cs")]
    [InlineData("/d/My Games/Night Owl/Assets/Player.cs", "•••••/Player.cs")]
    [InlineData("/mnt/d/My Games/Night Owl/Assets/Player.cs", "•••••/Player.cs")]
    // Ones Deventry doesn't know of, with the slashes prose has too: in quotes a space is the name's, and out of them a folder's words read as a title's do.
    [InlineData("""& "C:/Program Files/Epic Games/UE_5.6/Engine/Build.bat" Editor Win64""", """& "•••••/Build.bat" Editor Win64""")]
    [InlineData("ls 'E:/client work/acme and co/plan.md' b/c", "ls '•••••/plan.md' b/c")]
    [InlineData("\"E:/a very long name of a folder/plan.md", "\"•••••/plan.md")]
    [InlineData("C:/Program Files (x86)/Epic Games/UE 5.6/Build.bat", "•••••/Build.bat")]
    [InlineData("Copy E:/b/a.cs Tests/b.cs", "Copy •••••/a.cs Tests/b.cs")]
    [InlineData("It's in E:/b/app and/or D:/c/app", "It's in •••••/app and/or •••••/app")]
    // A neighbor of a folder Deventry knows is in the same folder.
    [InlineData("D:/My Games/Day Owl.zip", "•••••/Day Owl.zip")]
    // The home folder's own name is the user's, so it goes too; another folder keeps its name.
    [InlineData(@"C:\Users\samdoe", "•••••")]
    [InlineData(@"C:\Users\samdoe\", "•••••")]
    [InlineData("cd C:/Users/samdoe && ls", "cd ••••• && ls")]
    [InlineData(@"D:\My Games\Night Owl", @"•••••\Night Owl")]
    // In a sentence, a command and a compiler's line.
    [InlineData(@"I changed C:\src\a.cs, and D:\b\c.cs too.", @"I changed •••••\a.cs, and •••••\c.cs too.")]
    [InlineData(@"Look in C:\src\app and then run the tests", @"Look in •••••\app and then run the tests")]
    [InlineData(@"C:\src\app\a.cs(12,5): error CS1002: ; expected", @"•••••\a.cs(12,5): error CS1002: ; expected")]
    [InlineData("""git -C "C:\src\app" status""", """git -C "•••••\app" status""")]
    [InlineData("PATH=C:\\bin\\a;D:\\b\\c", "PATH=•••••\\a;•••••\\c")]
    public void A_path_keeps_only_its_last_name(string text, string hidden) => Assert.Equal(hidden, Windows.Hide(text));

    [Theory]
    [InlineData("/Users/samdoe/src/Orbit/Player.cs", "•••••/Player.cs")]
    [InlineData("/home/alex/app/main.py:12", "•••••/main.py:12")]
    [InlineData("/Volumes/Work/Acme/plan.md", "•••••/plan.md")]
    [InlineData("/private/var/folders/x1/T/out.txt", "•••••/out.txt")]
    [InlineData("/Users/samdoe", "•••••")]
    [InlineData("/Volumes/Work Drive/Acme - 2027/plan.md", "•••••/plan.md")]
    [InlineData("/opt/Application Support/Acme/log.txt is new", "•••••/log.txt is new")]
    // Deventry knows the project's folder, so its odd place and its space don't matter.
    [InlineData("/code/Night Owl/Assets/Player.cs", "•••••/Player.cs")]
    [InlineData("/code/Night Owl", "•••••/Night Owl")]
    [InlineData("file:///code/Night Owl/Player.cs", "file:•••••/Player.cs")]
    [InlineData("cat /Users/samdoe/My\\ Notes/todo.md", "cat •••••/todo.md")]
    [InlineData("PATH=/opt/homebrew/bin:/Users/samdoe/bin", "PATH=•••••/bin:•••••/bin")]
    public void A_path_from_the_root_keeps_only_its_last_name(string text, string hidden) => Assert.Equal(hidden, Mac.Hide(text));

    [Theory]
    [InlineData("Signed in as sam.doe+work@example.co.uk.", "Signed in as •••••.")]
    [InlineData("Author: Sam <sam@example.com>", "Author: Sam <•••••>")]
    // The user's names, wherever they're written.
    [InlineData("samdoe@ATLAS-PC MINGW64", "•••••@••••• MINGW64")]
    [InlineData("C--Users-samdoe-src-Orbit", "C--Users-•••••-src-Orbit")]
    [InlineData("https://github.com/octosam/orbit", "https://github.com/•••••/orbit")]
    [InlineData("Owner: SAMDOE", "Owner: •••••")]
    public void Addresses_and_the_users_names_are_hidden(string text, string hidden) => Assert.Equal(hidden, Windows.Hide(text));

    [Theory]
    [InlineData("src/Game/Player.cs")]
    [InlineData(@"src\Game\Player.cs")]
    [InlineData("https://example.com/home/samples/a.html")]
    [InlineData("http://localhost:8080/api/users")]
    [InlineData("GET /api/v1/users/42")]
    [InlineData("/review-pr 171")]
    [InlineData("and/or, 1/2/2027, 24/7")]
    [InlineData("git@github.com:dotBunny/Deventry.git")]
    [InlineData("npm install react@18.3.1-beta.rc @types/node")]
    [InlineData("var x = a ? b : c; // done")]
    [InlineData("samdoesnt")]
    [InlineData("The quick brown fox")]
    [InlineData("")]
    public void What_isnt_private_stays(string text)
    {
        Assert.Empty(Windows.Find(text));
        Assert.Same(text, Windows.Hide(text));
    }

    [Fact]
    public void A_common_user_name_is_hidden_only_in_a_path()
    {
        var filter = new PrivacyFilter("/home/dev", ["dev"]);

        Assert.Equal("npm run dev", filter.Hide("npm run dev"));
        Assert.Equal("cd •••••", filter.Hide("cd /home/dev"));
        Assert.Equal("•••••/a.ts", filter.Hide("/home/dev/app/a.ts"));
    }

    [Fact]
    public void With_nothing_known_about_the_user_paths_and_addresses_are_still_hidden()
    {
        var filter = new PrivacyFilter();

        Assert.Equal(@"•••••\a.cs by •••••", filter.Hide(@"D:\x\a.cs by sam@example.com"));
        Assert.Equal("samdoe", filter.Hide("samdoe"));
    }

    [Fact]
    public void Spans_say_where_in_the_text_each_part_is()
    {
        const string text = @"Edit D:\src\a.cs for sam@example.com";

        var spans = Windows.Find(text);

        Assert.Equal([@"D:\src", "sam@example.com"], spans.Select(s => text.Substring(s.Start, s.Length)));
    }

    [Fact]
    public void A_long_output_is_read_in_moments()
    {
        var output = new StringBuilder();
        for (var i = 0; i < 20_000; i++)
        {
            output.Append(@"  Deventry.App -> C:\Users\samdoe\src\Orbit\bin\Debug\net10.0\Deventry.dll, a/b and c ").Append(i).Append('\n');
        }
        var text = output.ToString();
        var clock = Stopwatch.StartNew();

        Assert.Equal(20_000, Windows.Find(text).Count);

        // About 60 ms here: a bound for a pattern gone wrong, not for a slow runner.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"It took {clock.Elapsed}.");
    }
}
