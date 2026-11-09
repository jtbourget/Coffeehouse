using Coffeehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Data
{
    /// <summary>
    /// Seeds authentic future state-level statewide race data for Alabama (AL).
    /// Focuses exclusively on upcoming future election cycles (2027/2028+).
    /// 2026 elections are omitted as they have concluded.
    /// Federal contests are excluded (handled by FEC service) and local contests are omitted.
    /// </summary>
    public static class AlCandidateSeeder
    {
        public static void SeedAlabamaElections(AppDbContext context)
        {
            Seed2028StatewideElection(context);
        }

        private static void Seed2028StatewideElection(AppDbContext context)
        {
            const string electionName = "2028 Alabama Statewide Election";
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
                    OfficeName = "ALABAMA PUBLIC SERVICE COMMISSION (PRESIDENT)",
                    OcdId = "ocd-division/country:us/state:al",
                    Candidates = new List<Candidate>()
                },
                new Contest
                {
                    OfficeName = "ALABAMA SUPREME COURT (PLACE 1)",
                    OcdId = "ocd-division/country:us/state:al",
                    Candidates = new List<Candidate>()
                },
                new Contest
                {
                    OfficeName = "ALABAMA COURT OF CIVIL APPEALS (PLACE 1)",
                    OcdId = "ocd-division/country:us/state:al",
                    Candidates = new List<Candidate>()
                },
                new Contest
                {
                    OfficeName = "ALABAMA COURT OF CRIMINAL APPEALS (PLACE 1)",
                    OcdId = "ocd-division/country:us/state:al",
                    Candidates = new List<Candidate>()
                }
            };

            // Remove any past or non-statewide contests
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

                    foreach (var incCandidate in incoming.Candidates)
                    {
                        var existCand = existing.Candidates.FirstOrDefault(c =>
                            string.Equals(c.Name, incCandidate.Name, StringComparison.OrdinalIgnoreCase));

                        if (existCand == null)
                        {
                            existing.Candidates.Add(incCandidate);
                        }
                        else
                        {
                            existCand.Party = incCandidate.Party;
                            existCand.PhotoUrl = incCandidate.PhotoUrl;
                            existCand.Bio = incCandidate.Bio;
                            existCand.CampaignWebsite = incCandidate.CampaignWebsite;
                        }
                    }
                }
            }
        }
    }
}
