using Coffeehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Data
{
    /// <summary>
    /// Seeds authentic future state-level statewide race data for Arkansas (AR).
    /// Focuses exclusively on upcoming future election cycles (2027/2028+).
    /// 2026 elections are omitted as they have concluded.
    /// Federal contests are excluded (handled by FEC service) and local contests are omitted.
    /// </summary>
    public static class ArCandidateSeeder
    {
        public static void SeedArkansasElections(AppDbContext context)
        {
            Seed2028StatewideElection(context);
        }

        private static void Seed2028StatewideElection(AppDbContext context)
        {
            const string electionName = "2028 Arkansas Statewide Election";
            var election = context.Elections
                .Include(e => e.Contests)
                    .ThenInclude(c => c.Candidates)
                .FirstOrDefault(e => e.Name == electionName);

            if (election == null)
            {
                election = new Election
                {
                    Name = electionName,
                    ElectionDate = new DateTime(2028, 11, 7),
                    VotingLocationName = "Assigned County Polling Location",
                    VotingLocationAddress = "Assigned to registered voter municipal address",
                    Contests = new List<Contest>()
                };
                context.Elections.Add(election);
            }

            var statewideContests = new List<Contest>
            {
                new Contest
                {
                    OfficeName = "ARKANSAS SUPREME COURT (ASSOCIATE JUSTICE POSITION 2)",
                    OcdId = "ocd-division/country:us/state:ar",
                    Candidates = new List<Candidate>()
                }
            };

            // Remove non-statewide contests
            election.Contests.RemoveAll(c => c.OfficeName.Contains("SENATOR") || c.OfficeName.Contains("CONGRESS") || c.OfficeName.Contains("PRESIDENT"));

            MergeContests(election, statewideContests);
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
