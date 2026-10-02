using System.ComponentModel.DataAnnotations;

namespace Academy.Models
{
    public class Discipline
    {
        public int Id { get; set; }

        [Display(Name = "Название")]
        public string? Name { get; set; }

        public ICollection<TeacherDiscipline> TeacherDisciplines { get; set; } = new List<TeacherDiscipline>();
    }
}
