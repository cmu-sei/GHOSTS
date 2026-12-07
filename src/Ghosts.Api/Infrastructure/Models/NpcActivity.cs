using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Ghosts.Api.Infrastructure.Models;

[Table("npc_activity")]
public class NpcActivity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }
    public Guid NpcId { get; set; }
    public ActivityTypes ActivityType { get; set; }
    public string Detail { get; set; }
    public DateTime CreatedUtc { get; set; }

    public enum ActivityTypes
    {
        SocialMediaPost = 0,
        SocialMediaLike = 1,
        SocialMediaComment = 2,
        SocialMediaFollow = 3,
        SocialMediaDirectMessage = 5,
        NextAction = 10,
        /// <summary>An email the NPC sent; recorded by the Send Email workflow, which has no mail server to deliver through.</summary>
        EmailSent = 20,
        /// <summary>A file the NPC dropped where the audience can find it (the Drop File workflow).</summary>
        FileDropped = 21
    }
}
