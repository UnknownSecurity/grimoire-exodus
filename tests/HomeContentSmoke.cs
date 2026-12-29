using Grimoire.Utils;
using Newtonsoft.Json.Linq;
using System;
using System.Linq;
using System.Threading;

internal static class HomeContentSmoke
{
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static UpdateRelease Release(bool prerelease)
    {
        var release = new UpdateRelease();
        typeof(UpdateRelease).GetProperty("Version").SetValue(release, UpdateService.CurrentVersion, null);
        typeof(UpdateRelease).GetProperty("IsPrerelease").SetValue(release, prerelease, null);
        return release;
    }
    private static int Main(string[] arguments)
    {
        try
        {
            string html = @"<html><script>doSomething();</script><script>$('#calendar').fullCalendar({events:[
{title:'Darkon\u0027s Birthday',url:'http://www.artix.com/calendar/darkon/' + '?d=private-free-date',start:'2026-12-20'},
{title:'Double Boost',url:'https://www.artix.com/calendar/boost/',start:'2026-12-20',end:'2026-12-23'},
{title:'Release Update',url:'https://www.artix.com/calendar/release/',start:'2026-12-21'},
{title:'Duplicate',url:'https://evil.example/calendar/',start:'2026-12-20'},
{title:'Bad date',url:'https://www.artix.com/calendar/bad/',start:'2026-02-31'},
{title:'Darkon\u0027s Birthday',url:'http://www.artix.com/calendar/darkon/',start:'2026-12-20'}]});</script></html>";
            var events = HomeContentService.ParseCalendar(html);
            Assert(events.Count == 3, "Calendar parsing, deduplication or validation failed.");
            Assert(events.Any(item => item.Value<string>("title") == "Darkon's Birthday"), "Calendar string escapes were lost.");
            Assert(events.Any(item => item.Value<string>("kind") == "Boost" && item.Value<string>("endExclusive") == "2026-12-23"), "Boost duration was lost.");
            Assert(events.Any(item => item.Value<string>("kind") == "Release"), "Release category is missing.");
            Assert(HomeContentService.ParseCalendar("<html>changed format</html>").Count == 0, "Changed format must not invent events.");
            Assert(!HomeContentService.IsSourceUrl("https://www.artix.com.evil.example/calendar/")
                && !HomeContentService.IsSourceUrl("javascript:alert(1)")
                && !HomeContentService.IsSourceUrl("https://www.artix.com:8443/calendar/")
                && !HomeContentService.IsSourceUrl("https://user@www.artix.com/calendar/")
                && !HomeContentService.IsSourceUrl("file:///calendar/"), "Unsafe feed URLs were accepted.");
            Assert(HomeContentService.IsSourceUrl("https://github.com/UnknownSecurity/grimoire-exodus/compare/v1.8.0...v1.9.0")
                && !HomeContentService.IsSourceUrl("https://github.com/UnknownSecurity/grimoire-exodus-evil/releases")
                && !HomeContentService.IsSourceUrl("https://github.com/another-owner/grimoire-exodus/releases"), "Markdown links escaped the official project boundary.");
            var releases = HomeContentService.ParseReleases(JArray.Parse(@"[
{ 'id':1,'tag_name':'v0.1-alpha','name':'Preview','prerelease':true,'html_url':'https://github.com/UnknownSecurity/grimoire-exodus/releases/tag/v0.1-alpha','body':'<script>untrusted text</script>' },
{ 'id':2,'tag_name':'old-source-only','html_url':'https://github.com/UnknownSecurity/grimoire-exodus/releases/tag/old-source-only','body':'Historical description' },
{ 'id':3,'draft':true,'html_url':'https://github.com/UnknownSecurity/grimoire-exodus/releases/tag/draft' },
{ 'id':4,'html_url':'https://evil.example/releases/tag/evil' }]"));
            Assert(releases.Count == 2 && releases[0].Value<bool>("prerelease") && releases[1].Value<string>("body") == "Historical description", "Published release history was filtered as installer payloads.");
            Version applicationVersion;
            Assert(Version.TryParse(UpdateService.CurrentDisplayVersion, out applicationVersion), "The application version must remain numeric.");
            Assert(typeof(HomeContentService).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .Cast<System.Reflection.AssemblyInformationalVersionAttribute>().Single().InformationalVersion == UpdateService.CurrentDisplayVersion, "Application metadata must match the numeric display version without a release-channel suffix.");
            Assert(UpdateService.IsInstalledRelease(Release(true))
                && UpdateService.IsInstalledRelease(Release(false)), "Installed version detection must be independent of GitHub release status.");
            Console.WriteLine("Home content parser, source boundaries and numeric application version: PASS");
            if (arguments.Contains("--live"))
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90)))
                {
                    var calendar = HomeContentService.GetCalendarAsync(timeout.Token).GetAwaiter().GetResult();
                    Assert(((JArray)calendar["events"]).Count > 0, "The live calendar is empty.");
                    Console.WriteLine("Official Artix calendar integration: PASS");
                    var history = HomeContentService.GetReleasesAsync(timeout.Token).GetAwaiter().GetResult();
                    Assert(((JArray)history["releases"]).Count > 0, "The live release history is empty.");
                    Console.WriteLine("Official GitHub release history integration: PASS");
                }
            }
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception.Message); return 1; }
    }
}
