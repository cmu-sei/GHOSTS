// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using Ghosts.Animator.Models;
using Ghosts.Animator.Services;
using Newtonsoft.Json;

namespace Ghosts.Animator
{
    public static class Npc
    {
        public static NpcProfile NpcProfile { get; set; }

        public static NpcProfile Generate()
        {
            return Generate(new NpcGenerationConfiguration { Branch = MilitaryUnits.GetServiceBranch() });
        }

        public static NpcProfile Generate(Enums.MilitaryBranch branch)
        {
            return Generate(new NpcGenerationConfiguration { Branch = branch });
        }

        public static NpcProfile Generate(Enums.MilitaryBranch branch, string username)
        {
            return Generate(new NpcGenerationConfiguration { Branch = branch, Username = username });
        }

        public static NpcProfile Generate(NpcGenerationConfiguration config)
        {
            var civilian = config.Background == NpcBackground.Civilian;
            if (!civilian && !config.Branch.HasValue)
                config.Branch = MilitaryUnits.GetServiceBranch();

            NpcProfile = new NpcProfile
            {
                Id = Guid.NewGuid(),
                Unit = civilian ? null : MilitaryUnits.GetOneByServiceBranch(config.Branch.Value),
                Rank = civilian ? null : MilitaryRanks.GetRankByBranch(config.Branch.Value),
                BiologicalSex = PhysicalCharacteristics.GetBiologicalSex()
            };

            if (civilian)
                NpcProfile.Birthdate = DateTime.Now.AddDays(-AnimatorRandom.Rand.Next(22 * 365, 64 * 365));
            else if (NpcProfile.Rank?.Pay != null)
                NpcProfile.Birthdate = PhysicalCharacteristics.GetBirthdate(NpcProfile.Rank.Pay);
            NpcProfile.Health = HealthService.GetHealthProfile();
            // The health profile works from a rank and gives one to whoever has none: a civilian keeps none.
            if (civilian)
                NpcProfile.Rank = null;

            NpcProfile.Address.Add(Address.GetHomeAddress());

            if (!string.IsNullOrWhiteSpace(config.FullName))
            {
                // First word, and the rest as the last name: a target that names the NPC finds "First Last".
                var words = config.FullName.Trim().Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
                NpcProfile.Name = new NameProfile { First = words.Length > 0 ? words[0] : null, Last = words.Length > 1 ? words[1] : null };
            }
            else if (string.IsNullOrEmpty(config.Username))
                NpcProfile.Name = Name.GetName(NpcProfile.BiologicalSex);
            else
                NpcProfile.SetName(config.Username);

            NpcProfile.Password = Internet.GetPassword();
            NpcProfile.CellPhone = PhoneNumber.GetPhoneNumber();
            NpcProfile.HomePhone = PhoneNumber.GetPhoneNumber();

            NpcProfile.Workstation.Name = Internet.GetComputerName();
            NpcProfile.Workstation.Password = Internet.GetPassword();
            NpcProfile.Workstation.IPAddress = $"192.168.{AnimatorRandom.Rand.Next(2, 254)}.{AnimatorRandom.Rand.Next(2, 254)}";
            if (civilian)
            {
                var mailbox = string.IsNullOrWhiteSpace(config.MailUsername) ? Internet.GetWorkUserName(NpcProfile.Name.ToString()) : config.MailUsername.Trim();
                var domain = !string.IsNullOrWhiteSpace(config.Domain) ? config.Domain.Trim().ToLowerInvariant()
                    : !string.IsNullOrWhiteSpace(config.Employer) ? Internet.GetDomainFor(config.Employer)
                    : Internet.GetDomainName();
                NpcProfile.Email = $"{mailbox}@{domain}";
                NpcProfile.Workstation.Domain = domain;
                NpcProfile.Workstation.Username = mailbox;
            }
            else
            {
                NpcProfile.Email = Internet.GetMilEmail(NpcProfile.Name.ToString());
                NpcProfile.Workstation.Domain = Internet.GetMilDomainName();
                NpcProfile.Workstation.Username = Internet.GetMilUserName(NpcProfile.Name.ToString());
            }

            NpcProfile.Career.Strengths = Career.GetStrengths();
            NpcProfile.Career.Weaknesses = Career.GetWeaknesses();
            NpcProfile.Career.WorkEthic = Career.GetWorkEthic();
            NpcProfile.Career.TeamValue = Career.GetTeamValue();
            NpcProfile.Employment = EmploymentHistory.GetEmployment();
            if (civilian && NpcProfile.Employment.EmploymentRecords.Count > 0)
            {
                // The first record is the current job: the one the scenario states.
                var current = NpcProfile.Employment.EmploymentRecords[0];
                if (!string.IsNullOrWhiteSpace(config.Employer))
                {
                    current.Company = config.Employer.Trim();
                    current.Organization = current.Company;
                }
                if (!string.IsNullOrWhiteSpace(config.JobTitle))
                    current.JobTitle = config.JobTitle.Trim();
                current.Email = NpcProfile.Email;
                current.EmailSuffix = NpcProfile.Workstation.Domain;
            }

            NpcProfile.Family.Members = Family.GetMembers();

            NpcProfile.Finances.CreditCards = CreditCard.GetCreditCards();
            NpcProfile.Finances.NetWorth = CreditCard.GetNetWorth();
            NpcProfile.Finances.TotalDebt = CreditCard.GetTotalDebt();

            NpcProfile.ForeignTravel.Trips = Travel.GetTrips();

            NpcProfile.MentalHealth = MentalHealth.GetMentalHealth();
            NpcProfile.Accounts = Internet.GetAccounts(NpcProfile.Name.ToString());
            NpcProfile.Education = civilian ? Education.GetEducationProfile() : Education.GetMilEducationProfile(NpcProfile.Rank);

            NpcProfile.InsiderThreat = InsiderThreat.GetInsiderThreatProfile();

            NpcProfile.PhotoLink = PhysicalCharacteristics.GetPhotoUrl(NpcProfile.BiologicalSex);

            //10 digit DoD id number, as printed on a common access card
            if (!civilian)
                NpcProfile.CAC = $"{AnimatorRandom.Rand.Next(100000, 999999)}{AnimatorRandom.Rand.Next(1000, 9999)}";

            NpcProfile.Attributes = AttributesService.GetAttributes();

            NpcProfile.MotivationalProfile = MotivationalProfile.GetNew();

            var preferences = new List<Preference>();
            var i = 0;

            if (config.PreferenceSettings != null)
            {
                foreach (var p in config.PreferenceSettings)
                {
                    var score = p.Score;
                    if (p.ScoreLow > -1 && p.ScoreHigh > p.ScoreLow)
                        score = AnimatorRandom.Rand.Next(p.ScoreLow, p.ScoreHigh);
                    preferences.Add(new Preference { Id = i, Name = p.Name, Meta = p.Meta, Score = score });
                    i++;
                }

                NpcProfile.Preferences = preferences;
            }
            else
            {
                NpcProfile.Preferences = PreferenceService.GetPreferences();
            }

            return NpcProfile;
        }

        public static NpcProfile LoadFromFile(string filePath)
        {
            try
            {
                return JsonConvert.DeserializeObject<NpcProfile>(filePath);
            }
            catch (Exception e)
            {
                Console.WriteLine($"Error loading file: {e}");
                return null;
            }
        }
    }
}
