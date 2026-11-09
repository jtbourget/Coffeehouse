using Coffeehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Data
{
    /// <summary>
    /// Seeds authentic future state-level statewide race data for Alaska (AK).
    /// Focuses exclusively on upcoming future election cycles (2027/2028+).
    /// 2026 elections are omitted as they have concluded.
    /// Federal contests are excluded (handled by FEC service) and local contests are omitted.
    /// </summary>
    public static class AkCandidateSeeder
    {
        public static void SeedAlaskaElections(AppDbContext context)
        {
            Seed2028StatewideElection(context);
        }

        private static void Seed2028StatewideElection(AppDbContext context)
        {
            const string electionName = "2028 Alaska Statewide Election";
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
                    VotingLocationName = "Assigned State Polling Location",
                    VotingLocationAddress = "Assigned to registered voter municipal address",
                    Contests = new List<Contest>(),
                    Referendums = new List<Referendum>()
                };
                context.Elections.Add(election);
            }

            // Alaska Supreme Court & Court of Appeals 10-year term judicial retention questions
            election.Referendums ??= new List<Referendum>();
            if (!election.Referendums.Any(r => r.Title.Contains("Supreme Court Judicial Retention")))
            {
                election.Referendums.Add(new Referendum
                {
                    ElectionId = election.Id,
                    Title = "Alaska Supreme Court Judicial Retention",
                    Description = "Shall the Associate Justice of the Alaska Supreme Court standing for retention be retained in office for a term of ten years?",
                    OcdId = "ocd-division/country:us/state:ak"
                });
            }
        }
    }
}
