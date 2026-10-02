using System.ComponentModel.DataAnnotations;

namespace Academy.Models
{
    public class Student
    {
        public int Id { get; set; }

        [Display(Name = "ФИО")]
        public string? FullName { get; set; }

        [Display(Name = "Группа")]
        public int GroupId { get; set; }

        [Display(Name = "Группа")]
        public Group? Group { get; set; }
    }
}
