using System.ComponentModel.DataAnnotations;

namespace Academy.Models
{
    public class Teacher
    {
        public int Id { get; set; }

        [Display(Name = "ФИО")]
        public string? FullName { get; set; }

        public ICollection<TeacherDiscipline> TeacherDisciplines { get; set; } = new List<TeacherDiscipline>();
    }
}
