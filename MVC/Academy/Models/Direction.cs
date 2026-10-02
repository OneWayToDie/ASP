using System.ComponentModel.DataAnnotations;

namespace Academy.Models
{
    public class Direction
    {
        public int Id { get; set; }

        [Display(Name = "Название")]
        public string? Name { get; set; }

        [Display(Name = "Код")]
        public string? Code { get; set; }

        public ICollection<Group> Groups { get; set; } = new List<Group>();
    }
}
