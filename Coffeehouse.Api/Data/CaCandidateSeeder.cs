using Coffeehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Data
{
    /// <summary>
    /// Seeds authentic future state-level statewide race data for California (CA).
    /// Focuses exclusively on upcoming future election cycles (2027/2028+).
    /// 2026 elections are omitted as they have concluded.
    /// Federal contests are excluded (handled by FEC service) and local contests are omitted.
    /// </summary>
    public static class CaCandidateSeeder
    {
        public static void SeedCaliforniaElections(AppDbContext context)
        {
            Seed2028StatewideElection(context);
        }

        private static void Seed2028StatewideElection(AppDbContext context)
        {
            const string electionName = "2028 California Statewide Election";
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

            // Remove non-statewide contests
            election.Contests.RemoveAll(c => c.OfficeName.Contains("SENATOR") || c.OfficeName.Contains("CONGRESS") || c.OfficeName.Contains("PRESIDENT"));

            // Add Supreme Court retention measure
            election.Referendums ??= new List<Referendum>();
            if (!election.Referendums.Any(r => r.Title.Contains("Supreme Court Judicial Retention")))
            {
                election.Referendums.Add(new Referendum
                {
                    ElectionId = election.Id,
                    Title = "California Supreme Court Judicial Retention",
                    Description = "Shall the Associate Justice of the California Supreme Court standing for retention be retained in office for a term of twelve years?",
                    OcdId = "ocd-division/country:us/state:ca"
                });
            }
        }
    }
}
