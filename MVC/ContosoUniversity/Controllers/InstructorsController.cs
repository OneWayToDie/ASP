
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ContosoUniversity.Models;
using System.Reflection;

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
    public async Task<IActionResult> Edit(int? id)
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
        return View(instructor);
    }

    void PopulateASsignmentCourseData(Instructor instructor)
    {
        DbSet<Course> courses = _context.Courses;
        HashSet<int> assignedCourses =  new HashSet<int>
        (
            instructor.CourseAssignments.Select(c =>  c.CourseID)
        );
        List<AssignedCourseData> viewModel = new List<AssignedCourseData>();
        foreach (Course course in courses)
        {
            viewModel.Add
            (
                new AssignedCourseData 
                { 
                    CourseID = course.CourseID, 
                    AssemblyTitleAttribute = course.Title, 
                    Assigned = assignedCourses.Contains() 
                }
            );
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

        Task<bool> ok = TryUpdateModelAsync<Instructor>
        (
            instructor,
            "",
            i => i.FirstName, i => i.LastName, instructor => i.HireDate, i => i.OfficeAssignments
        );

        if (ok.IsCompleted)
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
