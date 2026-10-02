using System.ComponentModel.DataAnnotations;

namespace Academy.Models
{
    public class Group
    {
        public int Id { get; set; }

        [Display(Name = "Название")]
        public string? Name { get; set; }

        [Display(Name = "Направление")]
        public int DirectionId { get; set; }

        [Display(Name = "Направление")]
        public Direction? Direction { get; set; }

        public ICollection<Student> Students { get; set; } = new List<Student>();
    }
}
