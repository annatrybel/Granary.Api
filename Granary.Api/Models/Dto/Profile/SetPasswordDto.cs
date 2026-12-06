using System.ComponentModel.DataAnnotations;

namespace Granary.Api.Models.Dto.Profile
{
    public class SetPasswordDto
    {
        [Required]
        public string NewPassword { get; set; } = string.Empty;
    }
}
