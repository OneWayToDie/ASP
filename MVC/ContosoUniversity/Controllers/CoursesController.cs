using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using ContosoUniversity.Data;
using ContosoUniversity.Models;

namespace ContosoUniversity.Controllers
{
	public class CoursesController : Controller
	{
		private readonly ContosoUniversityContext _context;

		public CoursesController(ContosoUniversityContext context)
		{
			_context = context;
		}

		// GET: Courses
		public async Task<IActionResult> Index()
		{
			return View(await _context.Courses.ToListAsync());
		}

		// GET: Courses/Details/5
		public async Task<IActionResult> Details(int? id)
		{
			if (id == null)
			{
				return NotFound();
			}

			var course = await _context.Courses
				.FirstOrDefaultAsync(m => m.CourseID == id);
			if (course == null)
			{
				return NotFound();
			}

			return View(course);
		}

		// GET: Courses/Create
		public IActionResult Create()
		{
			PopulateDepartmentDropDownList();
			return View();
		}

		// POST: Courses/Create
		// To protect from overposting attacks, enable the specific properties you want to bind to.
		// For more details, see http://go.microsoft.com/fwlink/?LinkId=317598.
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> Create([Bind("CourseID,Title,Credits,DepartmentID")] Course course)
		{
			if (ModelState.IsValid)
			{
				_context.Add(course);
				await _context.SaveChangesAsync();
				return RedirectToAction(nameof(Index));
			}
			PopulateDepartmentDropDownList(course.DepartmentID);
			return View(course);
		}

		// GET: Courses/Edit/5
		public async Task<IActionResult> Edit(int? id)
		{
			if (id == null)
			{
				return NotFound();
			}

			var course = await _context.Courses.FindAsync(id);
			if (course == null)
			{
				return NotFound();
			}
			PopulateDepartmentDropDownList(course.DepartmentID);
			return View(course);
		}

		// POST: Courses/Edit/5
		// To protect from overposting attacks, enable the specific properties you want to bind to.
		// For more details, see http://go.microsoft.com/fwlink/?LinkId=317598.
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> Edit(int id, [Bind("CourseID,Title,Credits")] Course course)
		{
			if (id != course.CourseID)
			{
				return NotFound();
			}

			if (ModelState.IsValid)
			{
				try
				{
					_context.Update(course);
					await _context.SaveChangesAsync();
				}
				catch (DbUpdateConcurrencyException)
				{
					if (!CourseExists(course.CourseID))
					{
						return NotFound();
					}
					else
					{
						throw;
					}
				}
				PopulateDepartmentDropDownList(course.DepartmentID);
				return RedirectToAction(nameof(Index));
			}
			return View(course);
		}
		void PopulateDepartmentDropDownList(object selectedDepartments = null)
		{
			IQueryable<Department> departments = 
				from department in _context.Departments
				orderby department.Name
				select department;

			ViewBag.DepartmentID = new SelectList
				(
				departments.AsNoTracking(),
				"DepartmentID",
				"Name",
				selectedDepartments
				);
		}


		// GET: Courses/Delete/5
		public async Task<IActionResult> Delete(int? id)
		{
			if (id == null)
			{
				return NotFound();
			}

			var course = await _context.Courses
				.FirstOrDefaultAsync(m => m.CourseID == id);
			if (course == null)
			{
				return NotFound();
			}

			return View(course);
		}

		// POST: Courses/Delete/5
		[HttpPost, ActionName("Delete")]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> DeleteConfirmed(int id)
		{
			var course = await _context.Courses.FindAsync(id);
			if (course != null)
			{
				_context.Courses.Remove(course);
			}

			await _context.SaveChangesAsync();
			return RedirectToAction(nameof(Index));
		}

		private bool CourseExists(int id)
		{
			return _context.Courses.Any(e => e.CourseID == id);
		}
	}
}