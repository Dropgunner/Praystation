namespace Content.Client.Praystation.UI;

internal static class JobSearch
{
    public static bool Matches(string query, string job, string department)
    {
        foreach (var term in query.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!job.Contains(term, StringComparison.CurrentCultureIgnoreCase)
                && !department.Contains(term, StringComparison.CurrentCultureIgnoreCase))
                return false;
        }
        return true;
    }
}
