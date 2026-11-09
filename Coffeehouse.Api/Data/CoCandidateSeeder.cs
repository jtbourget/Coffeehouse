using Coffeehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Data
{
    /// <summary>
    /// Seeds authentic future state-level statewide race data for Colorado (CO).
    /// Focuses exclusively on upcoming future election cycles (2027/2028+).
    /// 2026 elections are omitted as they have concluded.
    /// Federal contests are excluded (handled by FEC service) and local contests are omitted.
    /// </summary>
    public static class CoCandidateSeeder
    {
        public static void SeedColoradoElections(AppDbContext context)
        {
            Seed2028StatewideElection(context);
        }

        private static void Seed2028StatewideElection(AppDbContext context)
        {
            const string electionName = "2028 Colorado Statewide Election";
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
                    VotingLocationName = "Assigned County Vote Center",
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
                    OfficeName = "COLORADO STATE BOARD OF EDUCATION (AT-LARGE)",
                    OcdId = "ocd-division/country:us/state:co",
                    Candidates = new List<Candidate>()
                },
                new Contest
                {
                    OfficeName = "UNIVERSITY OF COLORADO BOARD OF REGENTS (AT-LARGE)",
                    OcdId = "ocd-division/country:us/state:co",
                    Candidates = new List<Candidate>()
                }
            };

            // Remove non-statewide contests
            election.Contests.RemoveAll(c => c.OfficeName.Contains("SENATOR") || c.OfficeName.Contains("CONGRESS") || c.OfficeName.Contains("PRESIDENT"));

            MergeContests(election, statewideContests);

            // Add Supreme Court retention measure
            election.Referendums ??= new List<Referendum>();
            if (!election.Referendums.Any(r => r.Title.Contains("Supreme Court Judicial Retention")))
            {
                election.Referendums.Add(new Referendum
                {
                    ElectionId = election.Id,
                    Title = "Colorado Supreme Court Judicial Retention",
                    Description = "Shall the Justice of the Colorado Supreme Court standing for retention be retained in office for a term of ten years?",
                    OcdId = "ocd-division/country:us/state:co"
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
