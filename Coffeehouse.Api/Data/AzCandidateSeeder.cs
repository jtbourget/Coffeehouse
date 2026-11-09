using Coffeehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Data
{
    /// <summary>
    /// Seeds authentic future state-level statewide race data for Arizona (AZ).
    /// Focuses exclusively on upcoming future election cycles (2027/2028+).
    /// 2026 elections are omitted as they have concluded.
    /// Federal contests are excluded (handled by FEC service) and local contests are omitted.
    /// </summary>
    public static class AzCandidateSeeder
    {
        public static void SeedArizonaElections(AppDbContext context)
        {
            Seed2028StatewideElection(context);
        }

        private static void Seed2028StatewideElection(AppDbContext context)
        {
            const string electionName = "2028 Arizona Statewide Election";
            var election = context.Elections
                .Include(e => e.Contests)
                    .ThenInclude(c => c.Candidates)
                .Include(e => e.Referendums)
                .FirstOrDefault(e => e.Name == electionName);

            if (election == null)
            {
                election = new Election
                {
                    Name = electionName,
                    ElectionDate = new DateTime(2028, 11, 7),
                    VotingLocationName = "Assigned County Polling Location",
                    VotingLocationAddress = "Assigned to registered voter municipal address",
                    Contests = new List<Contest>(),
                    Referendums = new List<Referendum>()
                };
                context.Elections.Add(election);
            }

            var statewideContests = new List<Contest>
            {
                new Contest
                {
                    OfficeName = "ARIZONA CORPORATION COMMISSION",
                    OcdId = "ocd-division/country:us/state:az",
                    Candidates = new List<Candidate>()
                }
            };

            // Remove any non-statewide contests
            election.Contests.RemoveAll(c => c.OfficeName.Contains("SENATOR") || c.OfficeName.Contains("CONGRESS") || c.OfficeName.Contains("PRESIDENT"));

            MergeContests(election, statewideContests);

            // Add Supreme Court retention measure
            election.Referendums ??= new List<Referendum>();
            if (!election.Referendums.Any(r => r.Title.Contains("Supreme Court Judicial Retention")))
            {
                election.Referendums.Add(new Referendum
                {
                    ElectionId = election.Id,
                    Title = "Arizona Supreme Court Judicial Retention",
                    Description = "Shall the Justice of the Arizona Supreme Court standing for retention be retained in office?",
                    OcdId = "ocd-division/country:us/state:az"
                });
            }
        }

        private static void MergeContests(Election election, List<Contest> incomingContests)
        {
            election.Contests ??= new List<Contest>();

            foreach (var incoming in incomingContests)
            {
                var existing = election.Contests.FirstOrDefault(c =>
                    string.Equals(c.OfficeName, incoming.OfficeName, StringComparison.OrdinalIgnoreCase));

                if (existing == null)
                {
                    election.Contests.Add(incoming);
                }
                else
                {
                    existing.OcdId = incoming.OcdId;
                    existing.Candidates ??= new List<Candidate>();
                }
            }
        }
    }
}
