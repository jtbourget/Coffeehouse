using Coffeehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Data
{
    /// <summary>
    /// Seeds authentic future state-level statewide race data for Wisconsin (WI).
    /// Focuses exclusively on upcoming future election cycles (2027/2028+).
    /// 2026 elections are omitted as they have concluded.
    /// Federal contests are excluded (handled by FEC service) and local contests are omitted.
    /// </summary>
    public static class WiCandidateSeeder
    {
        public static void SeedWisconsinElections(AppDbContext context)
        {
            Seed2027SpringElection(context);
            Seed2028GeneralElection(context);
        }

        private static void Seed2028GeneralElection(AppDbContext context)
        {
            const string electionName = "2028 Wisconsin General Election";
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
                    VotingLocationName = "Assigned Municipal Polling Location",
                    VotingLocationAddress = "Assigned to registered voter municipal address",
                    Contests = new List<Contest>()
                };
                context.Elections.Add(election);
            }
        }

        private static void Seed2027SpringElection(AppDbContext context)
        {
            const string electionName = "2027 Wisconsin Spring Election";
            var election = context.Elections
                .Include(e => e.Contests)
                    .ThenInclude(c => c.Candidates)
                .FirstOrDefault(e => e.Name == electionName);

            if (election == null)
            {
                election = new Election
                {
                    Name = electionName,
                    ElectionDate = new DateTime(2027, 4, 6),
                    VotingLocationName = "Assigned Municipal Polling Location",
                    VotingLocationAddress = "Assigned to registered voter municipal address",
                    Contests = new List<Contest>()
                };
                context.Elections.Add(election);
            }

            var statewideContests = new List<Contest>
            {
                new Contest
                {
                    OfficeName = "JUSTICE OF THE SUPREME COURT",
                    OcdId = "ocd-division/country:us/state:wi",
                    Candidates = new List<Candidate>
                    {
                        new Candidate
                        {
                            Name = "Lyndsey Boon Brunette",
                            Party = "Nonpartisan",
                            PhotoUrl = "https://picsum.photos/200",
                            CampaignWebsite = "",
                            Bio = "Clark County Circuit Court Judge and former Clark County District Attorney running for a 10-year term on the Wisconsin Supreme Court, focusing on judicial impartiality, constitutional law, and rural access to justice."
                        },
                        new Candidate
                        {
                            Name = "Pedro A. Colón",
                            Party = "Nonpartisan",
                            PhotoUrl = "https://picsum.photos/200",
                            CampaignWebsite = "",
                            Bio = "Wisconsin Court of Appeals Judge (District I) and former member of the Wisconsin State Assembly running for the Wisconsin Supreme Court, emphasizing equal justice under law, civil liberties, and judicial transparency."
                        }
                    }
                },
                new Contest
                {
                    OfficeName = "STATE SUPERINTENDENT OF PUBLIC INSTRUCTION",
                    OcdId = "ocd-division/country:us/state:wi",
                    Candidates = new List<Candidate>
                    {
                        new Candidate
                        {
                            Name = "Dr. Jill Underly",
                            Party = "Nonpartisan",
                            PhotoUrl = "https://picsum.photos/200",
                            CampaignWebsite = "",
                            Bio = "Incumbent Wisconsin State Superintendent of Public Instruction advocating for public school funding, early literacy initiatives, teacher retention, and mental health support."
                        }
                    }
                }
            };

            // Remove non-statewide contests
            election.Contests.RemoveAll(c => c.OfficeName.Contains("SENATOR") || c.OfficeName.Contains("CONGRESS") || c.OfficeName.Contains("MAYOR"));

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
