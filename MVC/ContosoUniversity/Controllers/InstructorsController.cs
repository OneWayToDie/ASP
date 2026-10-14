
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ContosoUniversity.Models;
using ContosoUniversity.Models.ViewModels;

public class InstructorsController : Controller
{
    private readonly ContosoUniversityContext _context;

    public InstructorsController(ContosoUniversityContext context)
    {
        _context = context;
    }

    // GET: INSTRUCTORS
    public async Task<IActionResult> Index(int? id, int? courseID)
    {
        ContosoUniversity.Models.ViewModels.InstructorIndexData viewModel = new ContosoUniversity.Models.ViewModels.InstructorIndexData();
        viewModel.Instructors = await _context.Instructors
                                                          .Include(i => i.OfficeAssignments)
                                                          .Include(i => i.CourseAssignments)
                                                            .ThenInclude(ca => ca.Course)
                                                                .ThenInclude(c => c.Enrollments)
                                                                    .ThenInclude(e => e.Student)
                                                          .Include(i => i.CourseAssignments)
                                                            .ThenInclude(i => i.Course)
                                                                .ThenInclude(i => i.Department)
                                                          .AsNoTracking()
                                                          .OrderBy(i => i.LastName)
                                                          .ToListAsync();

        if (id != null)
        {
            ViewData["InstructorID"] = id.Value;
            Instructor instructor = viewModel.Instructors.Where(i => i.ID == id.Value).Single(); // <-- декларация здесь
            viewModel.Courses = instructor.CourseAssignments.Select(s => s.Course);

        }
        if (courseID != null)
        {
            ViewData["CourseID"] = courseID.Value;
            viewModel.Enrollments = viewModel.Courses.Where(c => c.CourseID == courseID)
                .Single().Enrollments;
        }

        //return View(await _context.Instructors.ToListAsync());
        return View(viewModel);
    }

    // GET: INSTRUCTORS/Details/5
    public async Task<IActionResult> Details(int? id)
    {
        if (id == null)
        {
            return NotFound();
        }

        var instructor = await _context.Instructors
            .Include(i => i.OfficeAssignments)
            .FirstOrDefaultAsync(m => m.ID == id);
        if (instructor == null)
        {
            return NotFound();
        }

        return View(instructor);
    }

    // GET: INSTRUCTORS/Create
    public IActionResult Create()
    {
        return View();
    }

    // POST: INSTRUCTORS/Create
    // To protect from overposting attacks, enable the specific properties you want to bind to.
    // For more details, see http://go.microsoft.com/fwlink/?LinkId=317598.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([Bind("ID,LastName,FirstName,HireDate,FullName,CourseAssignments,OfficeAssignments")] Instructor instructor)
    {
        if (ModelState.IsValid)
        {
            _context.Add(instructor);
            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Index));
        }
        return View(instructor);
    }

    // GET: INSTRUCTORS/Edit/5
    public async Task<IActionResult> Edit(int? id, string[] selectedCourses)
    {
        if (id == null)
        {
            return NotFound();
        }

        var instructor = await _context
                                        .Instructors
                                        .Include(i => i.OfficeAssignments)
                                        .Include(i => i.CourseAssignments)
                                            .ThenInclude(ca => ca.Course)
                                        .AsNoTracking()
                                        .FirstOrDefaultAsync(i => i.ID == id);

        if (instructor == null)
        {
            return NotFound();
        }
        PopulateASsignmentCourseData(instructor);
        return View(instructor);
    }

    void PopulateASsignmentCourseData(Instructor instructor)
    {
        DbSet<Course> courses = _context.Courses;
        HashSet<int> assignedCourses = new HashSet<int>
        (
            instructor.CourseAssignments.Select(c => c.CourseID)
        );
        List<AssignedCourseData> viewModel = new List<AssignedCourseData>();
        foreach (Course course in courses)
        {
            viewModel.Add
            (
                new AssignedCourseData
                {
                    CourseID = course.CourseID,
                    Title = course.Title,
                    Assigned = assignedCourses.Contains(course.CourseID)
                }
            );
        }
    }

    void UpdateInstructorCourses(string[] selectedCourses, Instructor instructor)
    {
        if (selectedCourses == null)
        {
            instructor.CourseAssignments = new List<CourseAssignment>();
            return;
        }

        HashSet<string> selectedCoursesHS = new HashSet<string>(selectedCourses);
        HashSet<int> instructorCoursesHS = new HashSet<int>
        (
            instructor.CourseAssignments.Select(c => c.Course.CourseID)
        );

        foreach (Course course in _context.Courses)
        {
            if (selectedCoursesHS.Contains(course.CourseID.ToString()))
            {
                if (!instructorCoursesHS.Contains(course.CourseID))
                {
                    instructor.CourseAssignments.Add
                    (
                        new CourseAssignment
                        {
                            InstructorID = instructor.ID,
                            CourseID = course.CourseID
                        }
                    );
                }
                else
                {
                    if (instructorCoursesHS.Contains(course.CourseID))
                    {
                        CourseAssignment courseToRemove =
                            instructor
                            .CourseAssignments
                            .FirstOrDefault(i => i.CourseID == course.CourseID);
                        _context.Remove(courseToRemove);
                    }
                }
            }
        }
    }

    // POST: INSTRUCTORS/Edit/5
    // To protect from overposting attacks, enable the specific properties you want to bind to.
    // For more details, see http://go.microsoft.com/fwlink/?LinkId=317598.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int? id, [Bind("ID,LastName,FirstName,HireDate,FullName,CourseAssignments,OfficeAssignments")] Instructor instructor)
    {
        if (id != instructor.ID)
        {
            return NotFound();
        }

        instructor = await _context.Instructors
                                   .Include(i => i.OfficeAssignments)
                                   .FirstOrDefaultAsync(i => i.ID == id);

        if (ModelState.IsValid)
        {
            try
            {
                _context.Update(instructor);
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!InstructorExists(instructor.ID))
                {
                    return NotFound();
                }
                else
                {
                    throw;
                }
            }
            return RedirectToAction(nameof(Index));
        }

        if (await TryUpdateModelAsync<Instructor>
        (
            instructor,
            "",
            i => i.FirstName, i => i.LastName, i => i.HireDate, i => i.OfficeAssignments
        ))
        {
            if (String.IsNullOrWhiteSpace(instructor.OfficeAssignments?.Location))
                instructor.OfficeAssignments = null;

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException ex)
            {
                ModelState.AddModelError("", "Невозможно обновить данные");
				return View(instructor);
			}
            return RedirectToAction(nameof(Details));
        }

        return View(instructor);
    }

    // GET: INSTRUCTORS/Delete/5
    public async Task<IActionResult> Delete(int? id)
    {
        if (id == null)
        {
            return NotFound();
        }

        var instructor = await _context.Instructors
            .FirstOrDefaultAsync(m => m.ID == id);
        if (instructor == null)
        {
            return NotFound();
        }

        return View(instructor);
    }

    // POST: INSTRUCTORS/Delete/5
    [HttpPost, ActionName("Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int? id)
    {
        var instructor = await _context.Instructors.FindAsync(id);
        if (instructor != null)
        {
            _context.Instructors.Remove(instructor);
        }

        await _context.SaveChangesAsync();
        return RedirectToAction(nameof(Index));
    }

    private bool InstructorExists(int? id)
    {
        return _context.Instructors.Any(e => e.ID == id);
    }
}
