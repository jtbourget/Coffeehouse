using System.Text.Json;
using Coffeehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Data
{
    /// <summary>
    /// Provides data seeding functionality for the database, seeding authentic statewide race data
    /// and purging all mock/fabricated data.
    /// </summary>
    public static class SeedData
    {
        /// <summary>
        /// Initializes the database with authentic state-by-state seed data and ensures all mock data is purged.
        /// </summary>
        /// <param name="context">The application database context.</param>
        public static void Initialize(AppDbContext context)
        {
            // Ensure the database is created and apply pending migrations
            context.Database.Migrate();

            // 1. Purge all past 2026 elections, legacy mock elections, contests, candidates, and profiles
            PurgeMockData(context);

            // 2. Remove what the Google Civic Information API stored, before the app stopped using it
            RemoveRetiredGoogleItems(context);

            // 3. Store the statewide races and measures checked against an official source
            VerifiedBallotSeeder.SeedAsync(context).GetAwaiter().GetResult();

            // 4. Clean candidate profiles
            SeedCandidateProfiles(context);

            context.SaveChanges();
        }

        /// <summary>
        /// Removes the races and referendums Google stored, with voters' picks in them, and the elections only Google listed
        /// (those with an ExternalId) once nothing is left in them. Federal, verified and local races are stored again by
        /// their own sources. Nothing is done once they are gone.
        /// </summary>
        public static void RemoveRetiredGoogleItems(AppDbContext context)
        {
            var contests = context.Contests.Where(c => c.Source == BallotSources.RetiredGoogle).ToList();
            var referendums = context.Referendums.Where(r => r.Source == BallotSources.RetiredGoogle).ToList();
            if (contests.Count == 0 && referendums.Count == 0) return;

            var contestIds = contests.Select(c => c.Id).ToList();
            var electionIds = contests.Select(c => c.ElectionId).Concat(referendums.Select(r => r.ElectionId)).Distinct().ToList();
            context.FavoriteCandidates.RemoveRange(context.FavoriteCandidates.Where(f => contestIds.Contains(f.ContestId)));
            context.Contests.RemoveRange(contests);
            context.Referendums.RemoveRange(referendums);
            context.SaveChanges();

            context.Elections.RemoveRange(context.Elections
                .Where(e => electionIds.Contains(e.Id) && e.ExternalId != null && !e.Contests.Any() && !e.Referendums.Any()));
            context.SaveChanges();
        }

        /// <summary>
        /// Actively detects and purges all placeholder, fabricated, or mock election data from the database.
        /// </summary>
        public static void PurgeMockData(AppDbContext context)
        {
            // Names of mock elections previously used as placeholders
            var mockElectionPatterns = new[]
            {
                "2026 General Election", // generic mock election
                "2027 Spring Primary",
                "2027 Spring Election",
                "2027 Ohio",
                "2027 Illinois",
                "2027 Pennsylvania",
                "2027 Texas",
                "2027 Missouri",
                "2028 Primary",
                "2028 General",
                "Presidential Preference",
                "Municipal"
            };

            var mockCandidates = new[]
            {
                "Maria Torres",
                "James Mitchell",
                "Robert Kim",
                "Angela Foster",
                "Jamal Wright",
                "Judge Angela Reynolds",
                "Brian M. Gallagher",
                "Marcus E. Vance",
                "Elena Rostova",
                "David K. Mitchell",
                "Patricia O'Connor",
                "Darren Sterling",
                "Mateo Alvarez",
                "Grace Lin",
                "Judge Evelyn Sterling",
                "Raymond K. Morales",
                "Sarah Dougherty",
                "Alejandro Garza",
                "Whitney Hayes",
                "Tasha Campbell",
                "Lucas Meyer",
                "Marcus Johnson",
                "Elena Rodriguez",
                "Patricia Nguyen",
                "Thomas Baker"
            };

            // Find all elections concluded in 2026 or earlier, matching mock patterns, or local municipal
            var electionsToPurge = context.Elections
                .Include(e => e.Contests)
                    .ThenInclude(c => c.Candidates)
                .Include(e => e.Referendums)
                .Where(e => e.ExternalId == null && // Elections Google listed are real, whatever their name
                            (e.ElectionDate < new DateTime(2027, 1, 1) ||
                             e.Name.Contains("2026") ||
                             mockElectionPatterns.Any(p => e.Name.Contains(p))))
                .ToList();

            // Also find any election that contains mock candidate names. Real FEC filers may share one, so skip those.
            var allElections = context.Elections
                .Include(e => e.Contests)
                    .ThenInclude(c => c.Candidates)
                .Include(e => e.Referendums)
                .Where(e => e.ExternalId == null)
                .ToList();

            foreach (var e in allElections)
            {
                if (!electionsToPurge.Contains(e))
                {
                    bool hasMockCandidate = e.Contests != null && e.Contests
                        .Any(c => c.Candidates != null && c.Candidates.Any(cand => cand.FecCandidateId == null && mockCandidates.Contains(cand.Name)));
                    if (hasMockCandidate)
                    {
                        electionsToPurge.Add(e);
                    }
                }
            }

            if (electionsToPurge.Count > 0)
            {
                // Picks must go first: the database refuses to delete a contest or candidate that a pick refers to.
                var contestIds = electionsToPurge.SelectMany(e => e.Contests ?? new()).Select(c => c.Id).ToList();
                context.FavoriteCandidates.RemoveRange(
                    context.FavoriteCandidates.Where(f => contestIds.Contains(f.ContestId)));

                foreach (var e in electionsToPurge)
                {
                    if (e.Contests != null && e.Contests.Count > 0)
                    {
                        foreach (var c in e.Contests)
                        {
                            if (c.Candidates != null && c.Candidates.Count > 0)
                            {
                                context.Candidates.RemoveRange(c.Candidates);
                            }
                        }
                        context.Contests.RemoveRange(e.Contests);
                    }
                    if (e.Referendums != null && e.Referendums.Count > 0)
                    {
                        context.Referendums.RemoveRange(e.Referendums);
                    }
                    context.Elections.Remove(e);
                }
                context.SaveChanges();
            }

            // Remove any standalone mock candidates
            var orphanMockCandidates = context.Candidates
                .Where(c => c.FecCandidateId == null && !BallotSources.Published.Contains(c.Contest!.Source) && mockCandidates.Contains(c.Name))
                .ToList();
            if (orphanMockCandidates.Count > 0)
            {
                var candidateIds = orphanMockCandidates.Select(c => c.Id).ToList();
                context.FavoriteCandidates.RemoveRange(
                    context.FavoriteCandidates.Where(f => candidateIds.Contains(f.CandidateId)));
                context.Candidates.RemoveRange(orphanMockCandidates);
                context.SaveChanges();
            }

            // Remove mock candidate profiles like "Jane Candidate"
            var mockProfiles = context.CandidateProfiles
                .Where(p => p.Name == "Jane Candidate" || p.Name == "Maria Torres" || p.Name == "Robert Kim")
                .ToList();
            if (mockProfiles.Count > 0)
            {
                context.CandidateProfiles.RemoveRange(mockProfiles);
                context.SaveChanges();
            }
        }

        private static void SeedCandidateProfiles(AppDbContext context)
        {
            var seedPaths = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "Data", "CandidateProfiles.json"),
                Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Data", "CandidateProfiles.json"),
                Path.Combine(Directory.GetCurrentDirectory(), "Data", "CandidateProfiles.json")
            };

            foreach (var path in seedPaths)
            {
                if (File.Exists(path))
                {
                    try
                    {
                        var json = File.ReadAllText(path);
                        var profiles = JsonSerializer.Deserialize<List<CandidateProfile>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        if (profiles != null && profiles.Count > 0)
                        {
                            foreach (var p in profiles)
                            {
                                if (p.Name == "Jane Candidate") continue; // skip mock
                                p.Id = 0;
                                p.Videos = new();
                                context.CandidateProfiles.Add(p);
                            }
                            context.SaveChanges();
                        }
                        break;
                    }
                    catch
                    {
                        // Ignore and continue
                    }
                }
            }
        }
    }
}
