using System.ComponentModel.DataAnnotations;

namespace Ollamas_Unplugged_Personality.Enums
{
    public enum FieldOfExpertise
    {
        [Display(Name = "General Discussion")]
        General = 1,
        [Display(Name = "Technology")]
        Technology = 2,
        [Display(Name = "Environment")]
        Environment = 3,
        [Display(Name = "Health and Wellness")]
        Health = 4,
        [Display(Name = "Science")]
        Science = 5,
        [Display(Name = "History")]
        History = 6,
        [Display(Name = "Literature")]
        Literature = 7,
        [Display(Name = "Philosophy")]
        Philosophy = 8,
        [Display(Name = "Art")]
        Art = 9,
        [Display(Name = "Sports")]
        Sports = 10,
        [Display(Name = "Culture")]
        Culture = 11,
        [Display(Name = "Travel")]
        Travel = 12,
        [Display(Name = "Food and Drink")]
        Food = 13,
        [Display(Name = "Politics")]
        Politics = 14,
        [Display(Name = "Education")]
        Education = 15,
        [Display(Name = "Psychology")]
        Psychology = 16,
        [Display(Name = "Economics")]
        Economics = 17,
        [Display(Name = "Entertainment")]
        Entertainment = 18,
        [Display(Name = "Music")]
        Music = 19,
        [Display(Name = "Religion")]
        Religion = 20,
        [Display(Name = "Social Issues")]
        SocialIssues = 21,
        [Display(Name = "Business")]
        Business = 22,
        [Display(Name = "Ethics")]
        Ethics = 23,
        [Display(Name = "Fashion")]
        Fashion = 24,
        [Display(Name = "Gaming")]
        Gaming = 25,
        [Display(Name = "Relationships")]
        Relationships = 26,
        [Display(Name = "Fitness")]
        Fitness = 27,
        [Display(Name = "Self-Improvement")]
        SelfImprovement = 28,
        [Display(Name = "Sustainability")]
        Sustainability = 29,
        [Display(Name = "Astronomy")]
        Astronomy = 30,
        [Display(Name = "Mathematics")]
        Mathematics = 31,
        [Display(Name = "Engineering")]
        Engineering = 32,
        [Display(Name = "Coding")]
        Coding = 33
    }
}
