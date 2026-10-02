using System.ComponentModel.DataAnnotations;

namespace Academy.Models
{
    public class TeacherDiscipline
    {
        public int Id { get; set; }

        [Display(Name = "Преподаватель")]
        public int TeacherId { get; set; }

        [Display(Name = "Преподаватель")]
        public Teacher? Teacher { get; set; }

        [Display(Name = "Дисциплина")]
        public int DisciplineId { get; set; }

        [Display(Name = "Дисциплина")]
        public Discipline? Discipline { get; set; }
    }
}
