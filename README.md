EquiBorrow - Campus Borrowing System
Authors:
    Dimakuta, Charles Asher C. - @arkmori, @haethusrein
    Lumapas, Jayvhine Mae D. - @ialil
Section Code: BSIT 3Cx
Desktop Application Development, Activity 1

---
This repository contains the architecture for the Campus Equipment Borrowing system.

1. Structure
The program is divided into distinct projects, each with distinct responsibilities.

1.a.   **`EquiBorrow.Domain`: Contains the core business concepts, entities, and rules of the system . This includes models like `Student`, `Equipment`, `Borrowing`, and `BorrowingStatus` . It has no dependencies on external frameworks or other projects in the solution.
1.b.   **`EquiBorrow.Application`**: Contains the application's use cases and coordinates domain objects . It defines the `Services` (e.g., `BorrowEquipServiceA`) that execute business operations and the `Interface` abstractions (e.g., `BorrowingResipositoryA`, `EquipmentRepositoryA`) needed to fetch and store data .
1.c.   **`EquiBorrow.Infrastructure`**: Contains the technical implementations for data access and external services . For this phase, it includes simple in-memory storage implementations like `MemoryBorrowRepos`, `MemoryEquiRepos`, and `MemoryStudentRepos` . 
1.d.   **`EquiBorrowing.Console`**: Acts as the presentation/execution layer that wires the dependencies together (Dependency Injection) and demonstrates the application flow (Successful and Failure cases).
1.e.   **`EquiBorrow.Tests`** *(Planned)*: Reserved for automated tests verifying application and domain behavior.

2. Dependency direction
The program enforced an inward dependency direction, making sure that business logic is completely isolated from the technical implementation details.

```text
EquiBorrowing.Console (Presentation)
        │
        ▼
EquiBorrow.Infrastructure ──────► EquiBorrow.Application
                                          │
                                          ▼
                                  EquiBorrow.Domain
```

2.a.   **Domain** depends on *nothing*.
2.b.   **Application** depends only on **Domain**.
2.c.   **Infrastructure** depends on **Application** (to implement its repository interfaces) and     **Domain** (to store/retrieve domain objects) .
2.d.   **Console/UI** depends on **Application** and **Infrastructure** (to configure dependency injection at startup).

3. Use Case Mapping
Listed below are three (3) use cases for the program.

UC-01 - Borrow Equipment
    Item            |   Description
Use Case            | Borrow Equipment
Primary Actor       | Student
Preconditions       | Student exists and IsActive == true;
                    | Equipment exists and IsAvailable == true;
                    | Student's active borrowings < MaxActiveBorrowings (3)
Main Action         | 1. The Student requests to borrow a piece of equipment by providing their Student ID and the Equipment ID.
                    | 2. The System validates the request details:
                    |   2.a. Verifies that the Student exists and is currently active (IsActive == true).
                    |   2.b. Verifies that the Equipment exists and is available (IsAvailable == true).
                    |   2.c. Verifies that the Student's total active borrowings are below the limit (< MaxActiveBorrowings).
                    | 3. The System creates a new Borrowing record with an active status.
                    | 4. The System updates the status of the requested Equipment to unavailable (IsAvailable = false).
                    | 5. The System persists both the new Borrowing record and the updated Equipment state to the database.
                    | 6. The System confirms the successful transaction by returning the newly created Borrowing details to the Student.
Expected Result     | New Borrowing returned with Status = Active and an assigned Id; equipment is persisted as unavailable
Possible Failure    | Student not found or inactive; equipment not found or unavailable; student already at max active borrowings; persistence/
                    | repository error.
---

UC-02 - Enforcing Borrowing Limit
    Item            |   Description
Use Case            | Enforcing Borrowing Limit
Primary Actor       | Borrowing System
Preconditions       | Student Exists
Main Action         | 1. The Borrowing system initiates the validation process for a student borrowing request.
                    | 2. The Service queries the repository for the student's active borrowings count (IBorrowingRepository.
                    | GetActiveCountByStudentIdAsync(studentId)).
                    | 3. The Service retrieves the count and evaluates it against the system parameter MaxActiveBorrowings.
                    | 4. The System branches based on the comparison result:
                    |   4.a. If count < MaxActiveBorrowings, the system allows the borrow flow to proceed to the next step.
                    |   4.b. If count >= MaxActiveBorrowings, the system halts the process and returns an error rejecting the borrow request.
Expected Result     | If count < MaxActiveBorrowings the borrow flow proceeds; otherwise the service rejects the borrow with an error
Possible Failure    | Repository returns wrong count (stale data), network/persistence failure, or returned borrowings not marked correctly so 
                    | count is inaccurate
---

UC-03 - Check & Update Equipment Availability
    Item            |   Description
Use Case            | Check & Update Equipment Availability
Primary Actor       | Equipment Manager
Preconditions       | Equipment record exists in IEquipmentRepository
Main Action         | 1. The Equipment Manager initiates the process to update equipment availability.
                    | 2. The System fetches the target equipment record from IEquipmentRepository.GetByIdAsync.
                    | 3. The System determines the transaction context and modifies the IsAvailable flag:
                    |   3.a. Sets IsAvailable = false if the item is being borrowed.
                    |   3.b. Sets IsAvailable = true if the item is being returned.
                    | 4. The System persists the updated equipment record using IEquipmentRepository.UpdateAsync.
Expected Result     | Equipment availability status is updated in the repository and subsequent queries reflect the new availability
Possible Failure    | Equipment not found; concurrent updates overwrite availability; repository persistence failure
---

4. Reflection
1. Why should the application service depend on a repository interface instead of directly depending on a database implementation?
        The application service should depend on a repository interface instead of a direct database implementation to separate the application's business logic from the technical components making up the program. This allows the application service to be easily tested, while also ensuring that errors that occur due to changing anything do not affect the overlying logic.

2. Which parts of your current solution could remain unchanged if SQLite were added later?
        The projects 'EquiBorrow.Domain' and 'EquiBorrow.Application' would remain intact regardless if SQLite were to be implemented later. Adding SQLite would only require creating new repository classes in the .Infastructure project of the program, as well as a reconfiguration of the startup config.

3. Which project would eventually contain Avalonia Views?
        A new project, 'Equiborrow.UI' would entirely replace the 'EquiBorrow.Console' project to house Avalonia Views, which will serve as the program's entry point.

4. Should an Avalonia button directly execute database queries? Why or why not?
        No, since making an Avalonia button directly execute database queries would violate separation of concerns by mixing UI logic with data access and business logic. Doing so also directly exposes the database to client-side code.

5.  What part of your implementation represents the actual business operation requested by the actor?
        The application service (BorrowEquipServiceA) represents the business operations requested by the actor. It handles validating the student, checking equipment availability, enforcing limits, and generating the borrowing record.

---



EquiBorrow.UI is the Avalonia desktop project added in this activity. It is the only new project in
the solution (EquiBorrow.slnx references EquiBorrow.UI, EquiBorrow.Application, EquiBorrow.Domain,
and EquiBorrow.Infrastructure). Its responsibilities are limited to presentation:

### Configuration

Set the PostgreSQL connection string in `src/EquiBorrow.UI/appsettings.Local.json` under
`ConnectionStrings:EquiBorrow`; this file is git-ignored and copied to the UI output directory.
Alternatively, set the `ConnectionStrings__EquiBorrow` environment variable. The tracked
`appsettings.json` contains only a password placeholder.

Views (MainWindow.axaml): lays out the Students, Equipment, and Borrowing sections using
Grid, StackPanel, and ListBox controls, and binds them to a ViewModel.
ViewModels (ViewModels/MainViewModel.cs): exposes ObservableCollection<T> properties
(Students, Equipments, StudentBorrows), selection state, input fields, a StatusMessage for
feedback, and RelayCommand instances (ViewModels/RelayCommand.cs) that the View binds its
buttons to (BorrowCommand, RefreshCommand, etc.).
Converters (Converters/BoolToBrushConverter.cs, Converters/BoolToTextConverter.cs):
small IValueConverter implementations used purely for display (e.g., turning IsAvailable
into a color or a friendlier "Active/Inactive" label).
Composition (Program.cs, App.axaml.cs, MainWindow.axaml.cs): starts the Avalonia
application and constructs the repository instances and the MainViewModel that the window's
DataContext is set to.

EquiBorrow.UI references only EquiBorrow.Application and EquiBorrow.Infrastructure. It does not
reference anything from EquiBorrow.Domain directly in its project file — domain types flow into the
UI transitively through the interfaces exposed by EquiBorrow.Application. Neither EquiBorrow.Domain
nor EquiBorrow.Application reference Avalonia, so the business rules stay usable outside of a desktop
context (e.g., from a console app or a test project).

Note on repository leftovers: the repository also contains an unrelated EquiBorow.Desktop
folder (an F# Avalonia cross-platform template for Android/iOS/Browser/Desktop) and stray
EquiBorrowing.Console / EquiBorrow.Console folders. None of these are referenced by
EquiBorrow.slnx and none of them are part of the working application — they are earlier
experiments that should be deleted before final submission so the project tree matches what is
actually built and graded.

6. Updated Architecture
Avalonia View (MainWindow.axaml)
        │
        │ Data Binding / Command
        ▼
MainViewModel (EquiBorrow.UI.ViewModels)
        │
        │ Application Operation
        ▼
Application Service (BorrowEquipmentService / ReturnEquipmentServices)
        │
        ├──────────► Domain (Student, Equipment, Borrowing, BorrowingStatus)
        │
        ▼
Repository Interface (IStudentRepository, IEquipmentRepository, IBorrowingRepository)
        ▲
        │
Infrastructure Implementation (InMemoryStudentRepository, InMemoryEquipmentRepository,
                                InMemoryBorrowingRepository)

The View never talks to a repository or a service directly — it only raises commands defined on the
ViewModel. The ViewModel never constructs domain rules itself; when it correctly follows the intended
pattern, it forwards the request to an Application service and reports back whatever the service
returns or throws.

7. Borrow Equipment Flow
The user selects a student in the Students list and an equipment item in the Equipment
list, then presses Borrow →.
The button's Command binding invokes MainViewModel.BorrowCommand, which runs the
BorrowAsync() method on the ViewModel.
The ViewModel checks that a student and an equipment item are selected and that the equipment
is marked available; if not, it sets StatusMessage so the user sees why the action did not
proceed. This is presentation-level validation (a required selection is missing).
On success, the equipment's repository record is fetched and updated, a new Borrowing is
created, and it is added through IBorrowingRepository.AddAsync.
RefreshStudentBorrowsAsync() reloads the selected student's active borrowings from the
repository into the StudentBorrows collection, and StatusMessage is updated to confirm the
transaction (e.g., "<Student> borrowed <Equipment>.").
Because Students, Equipments, and StudentBorrows are ObservableCollection<T> bound to the
View, the UI updates automatically once the ViewModel's data changes — no manual UI refresh code
is needed in the View.

Current implementation detail worth revisiting: BorrowAsync() in MainViewModel currently
re-checks IsAvailable and creates the Borrowing record itself rather than calling
BorrowEquipmentService.ExecuteAsync(...). The Application layer already implements the full rule
set (student existence/active check, equipment existence/availability check, and the
MaxActiveBorrowings limit) in BorrowEquipmentService, so per the "Required Rule" in Part E of
the activity, BorrowAsync() should be changed to call that service instead of re-implementing
availability/limit logic locally. Doing so is what actually exercises the limit-of-3 rule and the
inactive-student rule from the UI.

8. Return Equipment Flow

The business logic for returning equipment already exists in the Application layer:
ReturnEquipmentServices.ExecuteAsync(borrowingId) locates the borrowing, rejects it if it has
already been returned, marks it as Returned, and flips the related equipment's IsAvailable
back to true through IEquipmentRepository.UpdateAsync.

This is not yet wired into EquiBorrow.UI. MainWindow.axaml shows a student's currently
borrowed items ("Borrowed Items (Memory)") but does not expose a "Return" button, and
MainViewModel does not construct or call ReturnEquipmentServices. To satisfy Part F/Part J of
the activity, the remaining work is:

Add a Return button next to the borrowed-items list (or an Active Borrowings section as
described in Part C/Part J), bound to a new ReturnCommand.
Add ReturnCommand to MainViewModel, taking the selected Borrowing's id.
Have the command call _returnEquipmentService.ExecuteAsync(borrowingId) (the service should
be supplied through the ViewModel's constructor, not created with new inside the ViewModel).
On success, refresh StudentBorrows and Equipments so the returned item shows as available
again, and set StatusMessage accordingly; on failure (already returned, not found), show the
exception message in StatusMessage instead of throwing it into the UI.
9. Dependency Injection Status

The project references Microsoft.Extensions.DependencyInjection, but there is currently no
composition root that uses it. MainWindow.axaml.cs constructs the three in-memory repositories
and the MainViewModel directly with new:

```csharp
var studentRepository = new InMemoryStudentRepository();
var equipmentRepository = new InMemoryEquipmentRepository();
var borrowingRepository = new InMemoryBorrowingRepository();
var viewModel = new MainViewModel(studentRepository, equipmentRepository, borrowingRepository);
```

This keeps the singleton lifetime of the in-memory repositories correct for a single window (state
is not lost because one MainWindow instance owns one set of repository instances), and it does
follow constructor injection into the ViewModel. To match Part H of the activity more closely
before submission, this wiring should move into a small composition root (e.g., a ServiceCollection
configured in Program.cs or App.axaml.cs) that registers the repositories as singletons and the
application services / ViewModels as transient, then resolves MainViewModel for the window instead
of hand-assembling it in code-behind.

10. Architectural Reflection
Why should the View not call a repository directly?
The View's only job is to display state and forward user actions. If it called a repository
directly, presentation code would need to know about persistence and business rules (e.g., what
makes equipment "available"), which breaks the separation the whole architecture is built around
and makes the rules impossible to reuse or test outside the UI.
Why should business rules not be implemented in the ViewModel?
The ViewModel's job is to hold presentation state and translate user actions into calls on the
Application layer. If it re-implements rules like the borrowing limit or availability checks, the
same rule now exists in two places that can drift apart, and the rule can no longer be tested or
reused independently of Avalonia.
What is the responsibility of the ViewModel?
To hold the data a View binds to (selected items, input fields, observable collections), expose
commands the View can invoke, call the appropriate Application service when a command executes,
and translate the result — success or a thrown exception — into user-facing state such as
StatusMessage.
Why can the existing Application layer work without knowing that Avalonia is being used?
EquiBorrow.Application and EquiBorrow.Domain depend only on abstractions (IStudentRepository,
IEquipmentRepository, IBorrowingRepository) and plain .NET types. Nothing in those projects
references Avalonia, so they have no idea whether the caller is a desktop window, a console app,
or a test runner — they just receive method calls and return results or throw exceptions.
What advantage is gained from registering dependencies in one composition point?
A single composition root is the only place that needs to know which concrete repository or
service implementation is in use. Swapping InMemoryEquipmentRepository for a future
SqliteEquipmentRepository, for example, becomes a one-line change in that one place instead of
a search through every ViewModel that currently constructs repositories with new.
If the in-memory repository were replaced by SQLite later, which parts of the current interface
should remain largely unchanged?
EquiBorrow.Domain, EquiBorrow.Application (interfaces and services), and the Avalonia Views/
ViewModels in EquiBorrow.UI should remain unchanged, since they only depend on the repository
interfaces. Only EquiBorrow.Infrastructure (new Sqlite*Repository classes) and the composition
root's registrations would need to change.
11. Known Gaps Before Final Submission

For transparency, these are the differences between the current EquiBorrow.UI implementation and
the full Laboratory Activity 2 requirements, based on the current state of the code in this archive:

CommunityToolkit.Mvvm is not used. MainViewModel implements INotifyPropertyChanged by hand
and uses a hand-written RelayCommand rather than ObservableObject, [ObservableProperty], and
[RelayCommand] from CommunityToolkit.Mvvm, which Part G asks for.
Borrow logic is duplicated in the ViewModel instead of delegating to BorrowEquipmentService
(see Section 7 above), so the borrowing-limit and inactive-student rules are not actually enforced
from the UI yet.
Return Equipment is not wired into the UI even though ReturnEquipmentServices already exists
in the Application layer (see Section 8 above).
No composition root / DI container is used even though the package is referenced (see Section 9
above); the ViewModel and repositories are still constructed with new in MainWindow.axaml.cs.
No separate EquipmentView / BorrowingsView, so there is no navigation between sections as
described in Part C/Part J — both areas are shown together on one window instead.
Add/Update/Remove Student and Equipment exist in the UI but only mutate the in-memory
ObservableCollections shown on screen; they do not call back into the repositories, so those
changes do not persist the same way borrowing does.
Stray, unreferenced project folders (EquiBorow.Desktop F# template, EquiBorrowing.Console,
EquiBorrow.Console) remain in the repository and should be removed so the submitted structure
matches EquiBorrow.slnx.
EquiBorrow.Tests is still only planned; no automated tests exist yet.

---

1A. Relational Database Design

Student
│
│ 1
│
│ *
Borrowing
*
│
│ 1
│
Equipment

STUDENTS
Id               PK
Name
IsActive

EQUIPMENT
Id               PK
Name
IsAvailable

BORROWINGS
Id               PK
StudentId        FK
EquipmentId      FK
BorrowDate
ExpectedReturnDate
ReturnDate
Status

1B. Relational Database Design
Student
Column      |CLR Type   |SQL Type   |Null?  |Key/Constraint     |Notes
Id          |int        |INTEGER    |no     |PK(PK_STUDENTS)    |Primary Identifier
Name        |string     |TEXT       |no     |MaxLength(200)     |Human name; indexed recommended for lookups
IsActive    |bool       |INTEGER    |no     |NOT NULL           |controls borrow eligibility

Equipment
Column      |CLR Type   |SQL Type   |Null?  |Key/Constraint     |Notes
Id          |int        |INTEGER    |no     |PK(PK_EQUIPMENT)   |Primary Identifier
Name        |string     |TEXT       |no     |MaxLength(200)     |Equipment name
IsAvailable |bool       |INTEGER    |no     |NOT NULL           |availability flag; set false when borrowed

Borrowings
Column              |CLR Type       |SQL Type   |Null?  |Key/Constraint                    |Notes
Id                  |int            |INTEGER    |no     |PK(PK_BORROWING),AUTOINCREMENT    |Primary Identifier
StudentId           |int            |INTEGER    |no     |FK->STUDENTS(ID)                  |ON DELETE RESTRICT. References borrowing student
EquipmentId         |int            |INTEGER    |no     |FK->EQUIPMENT(ID)                 |ON DELETE RESTRICT. References borrowed equipment
BorrowDate          |DateTime       |TEXT       |no     |NOT NULL                          |When Borrowed
ExpectedReturnDate  |DateTime       |TEXT       |no     |NOT NULL                          |Planned return date
Status              |BorrowingStatus|INTEGER    |no     |NOT NULL                          |Enum stored as int (e.g., Active=0, Returned=1)
ReturnDate          |DateTime?      |TEXT       |YES    |NULLABLE                          |Actual Return date; optional

Relationships & Integrity Implementation
One-to-Many Relationships

Students (1) ➝ (M) Borrowings: Linked via Borrowings.StudentId.

Equipment (1) ➝ (M) Borrowings: Linked via Borrowings.EquipmentId.

Data Normalization: Borrowing records store StudentId and EquipmentId only. Student.Name and Equipment.Name are not duplicated inside the Borrowings table, utilizing JOINs to present names and adhering to the requirement to avoid storing unnecessary duplicate information.

Indexes & Constraints

Applied Indexes: IX_Borrowings_StudentId and IX_Borrowings_EquipmentId are present in the migration to optimize foreign key lookups.

Deletion Semantics: ON DELETE RESTRICT is applied to both foreign keys, preventing the deletion of students or equipment that have an existing borrowing history and preserving historical data.

Unique Partial Constraint (Recommended): A unique partial index on Borrowings(EquipmentId) WHERE Status = Active ensures a piece of equipment cannot have more than one active borrowing. (If SQLite portability is a concern, this must be enforced via application logic and transactions).

Lookup Indexes (Recommended): Non-unique indexes on Students.Name and Equipment.Name speed up searches.

Identity Constraints (Recommended): If student identity beyond a numeric Id is required, a unique StudentNumber column with a unique constraint should be added. Students.Id and Equipment.Id can be set to AUTOINCREMENT for database-assigned identity.

Transaction & Atomicity Guidance

A borrow operation must validate both Student.IsActive and Equipment.IsAvailable.

The system must check the student's active-borrow count (IBorrowingRepository.GetActiveCountByStudentIdAsync).

Creating the Borrowing row and setting Equipment.IsAvailable = false must occur inside a single transaction (DbContext transaction or single SaveChanges call in EF Core) to prevent race conditions.

2. SQLite and EF Core

Package Installation: Added Microsoft.EntityFrameworkCore, Microsoft.EntityFrameworkCore.Sqlite, and Microsoft.EntityFrameworkCore.Design to the Infrastructure project using the .NET CLI.

DbContext & Configuration: Created EquipmentBorrowingDbContext with DbSet properties for Student, Equipment, and Borrowing. Entity rules, relationships, and initial seed data (HasData) were defined using IEntityTypeConfiguration within OnModelCreating.

Repository Implementation: Created EF-backed repositories (EfStudentRepository, EfEquipmentRepository, EfBorrowingRepository) to execute asynchronous database queries while adhering to the existing application repository interfaces.

Dependency Injection & Startup: Configured the SQLite provider in Program.cs via services.AddDbContext using options.UseSqlite("Data Source=EquiBorrow.db") and registered the EF repositories as scoped services.

Database Migrations: Generated the InitialCreate migration (dotnet ef migrations add InitialCreate) and configured the application to automatically apply pending migrations and seed data on startup using db.Database.Migrate().

SQL Logging: Implemented EfCommandLoggingInterceptor and an IInspectionService (utilizing DbContext.ToQueryString()) to monitor and log the SQL statements generated by Entity Framework.

3. DBContext

The `EquipmentBorrowingDbContext` acts as the application's EF Core unit of work, mapping domain entities to a relational SQLite database. It exposes `DbSet` properties for Students, Equipment, and Borrowings, and uses `OnModelCreating` to configure schema constraints, relationships, and seed data to drive automated migrations. At runtime, it manages LINQ queries, state tracking, and atomic transactions (via `SaveChanges`).

Architecturally, the context must be registered as a scoped dependency. To maintain clean boundaries, it should strictly be accessed by infrastructure repositories—ensuring that EF Core-specific logic and types never leak into the application's UI or service layers.

4. Repository Transition
The application transitioned from ephemeral in-memory collections to persistent storage by implementing the existing repository interfaces with EF Core-backed repositories connected to a local SQLite database. This architectural shift ensures data survives application restarts, enables powerful LINQ querying, and leverages database-level constraints and transactions for data integrity, all while requiring zero changes to the higher-level application and UI layers.

To support this, the infrastructure layer was expanded to include the `EquipmentBorrowingDbContext`, specific entity configurations, and an `InitialCreate` migration that establishes the schema and initial seed data. Within the application's startup configuration, the DbContext and repositories are now registered as scoped services, and pending migrations are automatically applied on launch. Consequently, multi-entity operations are now executed atomically through a single `SaveChangesAsync` call, database constraints actively reinforce domain rules, and custom SQL logging interceptors capture the query evidence required for lab deliverables.

4. Migration Process
Using the .NET CLI (from the repository root)

To create the migration:
dotnet ef migrations add InitialCreate --project src/EquiBorrow.Infrastructure --startup-project src/EquiBorrow.UI --context EquipmentBorrowingDbContext

To update the database:
dotnet ef database update --project src/EquiBorrow.Infrastructure --startup-project src/EquiBorrow.UI --context EquipmentBorrowingDbContext

Using the Visual Studio Package Manager Console

(Ensure the Default project is set to EquiBorrow.Infrastructure and the Startup project is set to EquiBorrow.UI)

To create the migration:
Add-Migration InitialCreate -Context EquipmentBorrowingDbContext

To update the database:
Update-Database -Context EquipmentBorrowingDbContext

5. Persistence Demonstration

The pair verified database persistence through the following core steps:

Application Test: They performed a write operation in the UI (e.g., borrowing an item), completely closed the application, and restarted it to confirm the changes were still visible and accurately reloaded.

Database Inspection: They located the local EquiBorrow.db file and used a SQLite viewer to manually verify that the tables, new records, and __EFMigrationsHistory were correctly written to the disk.

Log Verification: They reviewed the generated output files (database-queries.sql and ef-commands.log) to confirm that the executed SQL statements were successfully captured during the session.

6. Architectural Reflection

1.	Because the app was layered and depended on repository interfaces; swapping the in-memory implementation for an EF/SQLite implementation only changed the infrastructure layer and DI registration — application and UI code stayed the same.
2.	To maintain separation of concerns and testability: DbContext is an infrastructure/unit-of-work concern with a scoped lifetime and EF-specific behavior that should be hidden behind repository/service abstractions, not leaked into presentation code.
3.	The repository maps domain operations to EF calls: it issues queries and updates via DbContext, persists changes (SaveChanges), enforces data access rules, and encapsulates transaction/CRUD details for the rest of the app.
4.	A migration records model/schema changes as code so EF can generate and apply the correct DDL to the database, keep schema versioning, and include seed data reliably across environments.
5.	Foreign keys enforce referential integrity (prevent orphaned borrow records), enable correct JOINs for queries, and let the database enforce delete/update rules (restrict/cascade) to keep data consistent.
6.	AsNoTracking skips EF change-tracking for the returned entities, reducing CPU and memory overhead for read-only queries and improving query performance.
7.	If you replace SQLite with another provider, only the infrastructure/DbContext provider configuration and possibly migrations/dialect-specific SQL need

12. UI Layout (MainWindow.axaml)

The main window was reorganized so related controls are grouped and the screen reads in a fixed order:

- **Header:** application name with the subtitle "Campus Equipment Borrowing System".
- **Three columns:** Students and Active Borrowings (left), Actions (center), Equipment (right).
- **Cards:** each area is wrapped in a `Border` with the `card` class, so every section has the same padding, border, and rounded corners.
- **Collapsible forms:** Add student, Edit selected student, Borrowing eligibility, Add equipment, and Edit selected equipment are `Expander` controls, so the lists stay visible and the forms open only when needed.
- **Shared styles:** card, text (`title`, `section`, `muted`), button, and list styles are defined once in `Window.Styles` instead of per control.
- **Selection color:** list selection uses a neutral highlight instead of the system accent color.
- **Primary action:** only the Borrow button uses the accent style.
- **Footer:** the "Working..." indicator on the left; Inspect SQL and Close on the right.

Only the layout and styling changed. Bindings, commands, and click handlers are the same, so the ViewModels and code-behind are unaffected.

13. Current Features

- Students: list, add, edit, borrowing history
- Equipment: list, "show available only" filter, add, edit, history
- Borrow equipment with an expected return date
- Active Borrowings list with Return selected and a confirm/cancel step
- Multi-item checkout
- Search borrowings
- Permit or restrict a student's borrowing eligibility
- Retry buttons when loading students, equipment, or borrowings fails
- Status messages and a busy indicator for feedback
- Inspect SQL to view the queries EF Core generated

## Laboratory Activity 4: PostgreSQL Setup, Run and Design Notes

**Authors:** Dimakuta, Charles Asher C. ([student ID]) and Lumapas, Jayvhine Mae D. ([student ID]), BSIT 3Cx

> Sections 1 to 11 below record earlier activities (in-memory and SQLite versions). Where they disagree with this section, this section is current: the app uses PostgreSQL, EF Core repositories, dependency injection and a working return workflow.

### Prerequisites

- .NET 10 SDK (the projects target `net10.0`)
- PostgreSQL 19 running locally
- Git
- EF Core CLI tool: `dotnet tool install --global dotnet-ef`
- Optional: pgAdmin or psql to inspect the database

### Installation

```bash
git clone [repo url]
cd EquiBorrow
dotnet restore
dotnet build
```

### Configuration (no secrets in the repository)

The app reads `ConnectionStrings:EquiBorrow` from these sources, later ones overriding earlier ones:

1. `src/EquiBorrow.UI/appsettings.json` (tracked, placeholder password only)
2. `src/EquiBorrow.UI/appsettings.Local.json` (git-ignored, your real settings)
3. The environment variable `ConnectionStrings__EquiBorrow`

Option A: create `src/EquiBorrow.UI/appsettings.Local.json`:

```json
{
  "ConnectionStrings": {
    "EquiBorrow": "Host=localhost;Port=5432;Database=equiborrow;Username=postgres;Password=YOUR_PASSWORD"
  }
}
```

Option B (PowerShell, current terminal only):

```powershell
$env:ConnectionStrings__EquiBorrow = "Host=localhost;Port=5432;Database=equiborrow;Username=postgres;Password=YOUR_PASSWORD"
```

Never commit a real password. If no connection string is configured, the app prints a message and exits.

### Database and migrations

EF Core creates the `equiborrow` database if it does not exist. The migrations are `InitialCreate` (tables, keys, constraints, indexes) and `AddConcurrencyToken` (PostgreSQL `xmin` row version).

The app applies pending migrations automatically at startup. To apply them manually (set the environment variable from Option B in the same terminal first):

```bash
dotnet ef database update --project src/EquiBorrow.Infrastructure --startup-project src/EquiBorrow.UI --context EquipmentBorrowingDbContext
```

To test on a clean database, run `DROP DATABASE equiborrow;` in psql (disposable data only), then run the command above or start the app.

### Initial data

After migrating, the app inserts sample data only if the students, equipment and borrowings tables are all empty, inside one transaction. An existing database is never overwritten. The sample data has 11 students (4 restricted), 10 equipment items (3 unavailable), 3 active and 2 returned borrowings, and several students and items with no history (for example student 2024-0005 and item EQ-107).

### Run

```bash
dotnet run --project src/EquiBorrow.UI
```

EF Core commands are logged to `logs/ef.log` in the working directory.

### Architecture

Avalonia View → ViewModel → Application service → repository interfaces (`IUnitOfWork`) → EF Core repositories → PostgreSQL.

| Project | Responsibility |
| --- | --- |
| EquiBorrow.Domain | Student, Equipment, Borrowing, BorrowingStatus |
| EquiBorrow.Application | Services for each use case, repository interfaces, rules (limit of 3), operation results |
| EquiBorrow.Infrastructure | DbContext, entity configurations, migrations, EF repositories, unit of work |
| EquiBorrow.UI | Views, ViewModels, window factories, composition root (`Program.cs`) |

Views and ViewModels never use a DbContext or SQL. Only `Program.cs` reads the connection string and registers EF Core.

### DbContext lifetime and dependency injection

- `AddDbContextFactory` is registered at startup, with a singleton `IUnitOfWorkFactory`.
- Each operation creates one `EfUnitOfWork`, which creates one short-lived DbContext shared by the student, equipment and borrowing repositories, and is disposed when the operation ends.
- Application services and ViewModels are transient and depend on `IUnitOfWorkFactory`, never on a DbContext.
- Why: a desktop app has no request scope, and a DbContext is not thread-safe and keeps tracked state. A single long-lived context would be shared by concurrent async loads (history windows, search, checkout) and could return stale or conflicting data. A fresh context per operation also means every read sees the real database state, which supports restart and readback verification.

### Transaction and integrity decisions

- **Multi-item checkout (UC-06) is one unit of work.** The service loads the student and the selected items, rechecks eligibility, existence, availability, the limit of three and the expected return date, adds one borrowing per item, marks each item unavailable, then calls `CommitAsync` once. That opens an explicit transaction, saves, and commits. Any failure rolls everything back, so all changes commit or none do.
- **Revalidation happens at the transaction boundary**, against current database values and right before commit (BR-15).
- **PostgreSQL is the last line of defense (BR-16):** a partial unique index `UX_Borrowings_OneActivePerEquipment` allows one active borrowing per item; `UX_Students_StudentNumberKey` and `UX_Equipment_IdentifierKey` enforce case-insensitive, trimmed uniqueness; check constraints reject blank required fields and dates out of order; foreign keys use `ON DELETE RESTRICT` so history cannot be orphaned.
- **Concurrency:** `xmin` is the row version token. A conflicting write is rejected as stale and the UI refreshes.
- **Unknown commit outcome (BR-18):** if the connection is lost during commit, the service re-reads the state with a fresh unit of work and reports an unknown outcome. It does not retry automatically or claim a rollback.
- **Results:** services return an `OperationResult` (succeeded, rejected, stale, failed or unknown outcome), so ViewModels show messages without handling database exceptions.

changes; application and UI that use repository interfaces should remain unchanged (aside from any provider-specific features you used).

## Laboratory Activity 5 - REST API and desktop client
Setup, endpoints, tests, architecture decisions and the baseline record: see [docs/LAB5.md](docs/LAB5.md).

---

## Laboratory Activity 6 - Automated Verification and Regression Testing

### Test Infrastructure Setup & Execution Instructions

1. **PostgreSQL Prerequisites:** Ensure PostgreSQL 19 is running locally on `localhost:5432`, the `postgres` role has `LOGIN` and `CREATEDB` privileges, and the base `equiborrow_test` database exists (`TestDatabaseGuard` rejects any connection string whose database name does not contain `test` so the primary `equiborrow` database is never modified).
2. **Run the Automated xUnit Suite (24 test methods covering all 22 `TC6` scenarios):**

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
. .\scripts\Use-TestDb.ps1
dotnet test .\EquiBorrow.slnx --logger "trx;LogFileName=lab6-results.trx"
```

`TestDatabaseFixture` dynamically provisions an isolated `equiborrow_test_<random>` database, applies EF Core migrations, seeds the deterministic `TestDataset` (`S1`–`S4`, `E1`–`E7`) relative to fixed calendar date `D = 2026-11-30`, runs all 24 xUnit tests against the real ASP.NET Core HTTP pipeline and PostgreSQL 19, and drops the temporary database afterward.

### Implementation Baseline Record

| Field | Student Entry |
| :--- | :--- |
| **Authentic Lab 5 submitted commit, existing `lab5-submitted` tag, or verifiable snapshot** | Verified Lab 5 snapshot (`docs/LAB5.md`, `docs/baseline-record.md`, `docs/traceability-lab5.md`, `docs/test-execution-record.md`, and EF Core migration `20261118111549_AddConcurrencyToken`). |
| **How the baseline was verified; missing history or limitations** | Verified 5-project Clean Architecture solution (`Domain`, `Application`, `Infrastructure`, `Api`, `UI`), EF Core migrations, and Lab 5 records in `/docs`. No xUnit test project existed in the Lab 5 snapshot. |
| **Final Lab 6 commit and `lab6-submitted` tag** | Tag: `lab6-submitted` (created on final Lab 6 commit) |
| **Test project(s), isolated PostgreSQL setup, fixture/reset and `D`** | **Test Project:** `tests/EquiBorrow.Tests/EquiBorrow.Tests.csproj` (`CatalogAndBorrowingTests.cs`, `HistoryAndCrudTests.cs`, `EdgeCaseIntegrationTests.cs`, `TransportAndPersistenceTests.cs` — 24 xUnit methods).<br>**Isolated DB & Clock:** `TestDatabaseFixture.cs` enforces `TestDatabaseGuard`, dynamically creates/drops a disposable `equiborrow_test_<random>` database on PostgreSQL 19, runs EF migrations, and resets `TestDataset` (`S1`–`S4`, `E1`–`E7`) relative to fixed calendar date `D = 2026-11-30`. |
| **Significant refactoring and reproducible execution instructions** | **Refactoring:** Added explicit `xmin` projection to `FOR UPDATE` locking queries for PostgreSQL 19 row-version compatibility; configured `Testing` host environment in `TestDatabaseFixture` to skip `DatabaseInitializer` default sample seeding so `TestDataset.ResetAsync()` is the sole test seed; added `Contracts.cs` (`Api`) and `GetBorrowingService` / `GetEquipmentService` / `GetStudentService` (`Application`).<br>**Execution:** Start PostgreSQL 19, dot-source `. .\scripts\Use-TestDb.ps1`, and run `dotnet test .\EquiBorrow.slnx`. |

### Cross-Laboratory Requirements Traceability Matrix

| UC | BR | API | TC6 | Actual Test Implementation (`EquiBorrow.Tests`) | Execution Result | Evidence |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **UC-01** | BR-05–07, 10, 19 | API-01 | U01, E07 | `CatalogAndBorrowingTests.Catalog_returns_seeded_records_and_empty_list_without_changing_data`; `TransportAndPersistenceTests` (`E07a/b/c`) | Passed | `dotnet test` output (24/24 passed) |
| **UC-02** | BR-10, 19 | API-01 | U02 | `CatalogAndBorrowingTests.Available_filter_includes_only_available_equipment_and_returns_empty_when_none` | Passed | `dotnet test` output (24/24 passed) |
| **UC-03** | BR-08–11, 14–16, 19 | API-10, 13 | U03, E02, E03, E05, E07, E08 | `CatalogAndBorrowingTests.Single_checkout_returns_created_location_and_persists_with_fresh_context`; `EdgeCaseIntegrationTests` (`E02, E03, E05`); `TransportAndPersistenceTests` (`E07a/b/c, E08`) | Passed | `dotnet test` output + fresh `DbContext` readbacks |
| **UC-04** | BR-14, 19 | API-14 | U04, U09 | `CatalogAndBorrowingTests.Active_borrowings_list_returns_related_students_and_excludes_returned_rows`; `CatalogAndBorrowingTests` (`TC6-U09`) | Passed | `dotnet test` output (24/24 passed) |
| **UC-05** | BR-10, 13–14, 19 | API-12, 13 | U05, U14, E08 | `CatalogAndBorrowingTests` (`TC6-U05`); `HistoryAndCrudTests` (`TC6-U14`); `TransportAndPersistenceTests` (`TC6-E08`) | Passed | `dotnet test` output + fresh `DbContext` readbacks |
| **UC-06** | BR-08–12, 14–16, 19 | API-11 | U06, E02–E05, E07 | `CatalogAndBorrowingTests` (`TC6-U06`); `EdgeCaseIntegrationTests` (`TC6-E02`–`E05`); `TransportAndPersistenceTests` (`TC6-E07a/b/c`) | Passed | `dotnet test` output + rollback/fresh DB checks |
| **UC-07** | BR-14, 19 | API-03, 15 | U07 | `HistoryAndCrudTests` (`TC6-U07`) | Passed | `dotnet test` output (24/24 passed) |
| **UC-08** | BR-14, 19 | API-07, 16 | U08, U16 | `HistoryAndCrudTests` (`TC6-U08`, `TC6-U16`) | Passed | `dotnet test` output (24/24 passed) |
| **UC-09** | BR-17, 19 | API-14 | U09, E03 | `CatalogAndBorrowingTests` (`TC6-U09`); `EdgeCaseIntegrationTests` (`TC6-E03`) | Passed | `dotnet test` output (24/24 passed) |
| **UC-12** | BR-01–02, 16, 19 | API-03, 04 | U12, E01, E08 | `HistoryAndCrudTests` (`TC6-U12`); `EdgeCaseIntegrationTests` (`TC6-E01`); `TransportAndPersistenceTests` (`TC6-E08`) | Passed | `dotnet test` output + fresh `DbContext` readbacks |
| **UC-13** | BR-01–03, 14, 16, 19 | API-02, 03, 05, 15 | U13, E01, E06 | `HistoryAndCrudTests` (`TC6-U13`); `EdgeCaseIntegrationTests` (`TC6-E01`, `TC6-E06`) | Passed | `dotnet test` output (24/24 passed) |
| **UC-14** | BR-04, 08, 13–14, 19 | API-06, 10, 12 | U14 | `HistoryAndCrudTests` (`TC6-U14`) | Passed | `dotnet test` output (24/24 passed) |
| **UC-15** | BR-05–06, 10, 16, 19 | API-07, 08 | U15, E01, E08 | `HistoryAndCrudTests` (`TC6-U15`); `EdgeCaseIntegrationTests` (`TC6-E01`); `TransportAndPersistenceTests` (`TC6-E08`) | Passed | `dotnet test` output + fresh `DbContext` readbacks |
| **UC-16** | BR-05–07, 10, 14, 16, 19 | API-07, 09, 16 | U16, E01, E06 | `HistoryAndCrudTests` (`TC6-U16`); `EdgeCaseIntegrationTests` (`TC6-E01`, `TC6-E06`) | Passed | `dotnet test` output (24/24 passed) |

### API Contract Coverage Matrix (`API-01` to `API-16`)

| API Contract | Automated Scenario(s) | Actual HTTP Test / Result / Evidence |
| :--- | :--- | :--- |
| **API-01** | U01, U02 | `CatalogAndBorrowingTests` (`TC6-U01`, `TC6-U02`) — **Passed** (HTTP 200 seeded/filtered/empty) |
| **API-02** | U13 | `HistoryAndCrudTests` (`TC6-U13`) — **Passed** (HTTP 200 matching `ST-100` & empty non-match) |
| **API-03** | U07, U12, U13 | `HistoryAndCrudTests` (`TC6-U07`, `TC6-U12`, `TC6-U13`) — **Passed** (HTTP 200 / 404) |
| **API-04** | U12, E01 | `HistoryAndCrudTests` (`TC6-U12`), `EdgeCaseIntegrationTests` (`TC6-E01`) — **Passed** (HTTP 201 / 409) |
| **API-05** | U13, E01, E06 | `HistoryAndCrudTests` (`TC6-U13`), `EdgeCaseIntegrationTests` (`TC6-E01`, `TC6-E06`) — **Passed** (HTTP 200 / 400 / 409) |
| **API-06** | U14 | `HistoryAndCrudTests` (`TC6-U14`) — **Passed** (HTTP 200 eligibility restrict/permit) |
| **API-07** | U08, U15, U16 | `HistoryAndCrudTests` (`TC6-U08`, `TC6-U15`, `TC6-U16`) — **Passed** (HTTP 200 / 404) |
| **API-08** | U15, E01 | `HistoryAndCrudTests` (`TC6-U15`), `EdgeCaseIntegrationTests` (`TC6-E01`) — **Passed** (HTTP 201 / 409) |
| **API-09** | U16, E01, E06 | `HistoryAndCrudTests` (`TC6-U16`), `EdgeCaseIntegrationTests` (`TC6-E01`, `TC6-E06`) — **Passed** (HTTP 200 / 400 / 409) |
| **API-10** | U03, U14, E02, E03, E05, E07, E08 | `CatalogAndBorrowingTests` (`U03`), `HistoryAndCrudTests` (`U14`), `EdgeCaseIntegrationTests` (`E02, E03, E05`), `TransportAndPersistenceTests` (`E07, E08`) — **Passed** |
| **API-11** | U06, E02–E05, E07 | `CatalogAndBorrowingTests` (`U06`), `EdgeCaseIntegrationTests` (`E02`–`E05`), `TransportAndPersistenceTests` (`E07`) — **Passed** |
| **API-12** | U05, U14, E08 | `CatalogAndBorrowingTests` (`U05`), `HistoryAndCrudTests` (`U14`), `TransportAndPersistenceTests` (`E08`) — **Passed** |
| **API-13** | U03, U05, E08 | `CatalogAndBorrowingTests` (`U03`, `U05`), `TransportAndPersistenceTests` (`E08`) — **Passed** |
| **API-14** | U04, U09, E03 | `CatalogAndBorrowingTests` (`U04`, `U09`), `EdgeCaseIntegrationTests` (`E03`) — **Passed** |
| **API-15** | U07, U13 | `HistoryAndCrudTests` (`TC6-U07`, `TC6-U13`) — **Passed** (HTTP 200 / 404) |
| **API-16** | U08, U16 | `HistoryAndCrudTests` (`TC6-U08`, `TC6-U16`) — **Passed** (HTTP 200 / 404) |

### Test Execution Record (`24` Automated Methods + `2` Manual Checks)

| Test Case ID | Actual Test Implementation / Manual Method | Expected Result | Observed Result | Execution Status | Defect Ref | Correction | Retest Result | Evidence Location |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **TC6-U01** | `CatalogAndBorrowingTests` (xUnit + `WebApplicationFactory`) | HTTP 200 exact 7 items, then `[]`; no DB changes | Returned 7 seeded items and `[]` on empty DB; DB unchanged | **Passed** | `DEF-01` | Skipped default API seed in `Testing` host | **Passed** (24/24) | `dotnet test` output |
| **TC6-U02** | `CatalogAndBorrowingTests` (xUnit + `WebApplicationFactory`) | HTTP 200 `E2, E3, E6, E7` only, then `[]` | Returned only available items and `[]` when none available | **Passed** | `DEF-01` | Skipped default API seed in `Testing` host | **Passed** (24/24) | `dotnet test` output |
| **TC6-U03** | `CatalogAndBorrowingTests` (xUnit + fresh `DbContext`) | HTTP 201 + `Location`; GET 200; fresh DB `S4/E2` active & `E2` unavailable | Returned 201 + `Location`, GET 200, and fresh DB readback matched | **Passed** | `DEF-02` | Selected `xmin` explicitly in locking queries | **Passed** (24/24) | `dotnet test` output |
| **TC6-U04** | `CatalogAndBorrowingTests` (xUnit + `WebApplicationFactory`) | HTTP 200 `E1, E4, E5` with students; `E3` excluded | Returned active records only with matching student details | **Passed** | `DEF-01` | Isolated test seed via `TestDataset.ResetAsync` | **Passed** (24/24) | `dotnet test` output |
| **TC6-U05** | `CatalogAndBorrowingTests` (xUnit + fresh `DbContext`) | HTTP 200 Returned dated `D`, `E1` available; repeat returns 409 | Transitioned to `Returned`, freed `E1`, rejected repeat with 409 | **Passed** | `DEF-02` | Fixed PostgreSQL 19 `xmin` row-version query | **Passed** (24/24) | `dotnet test` output |
| **TC6-U06** | `CatalogAndBorrowingTests` (xUnit + fresh `DbContext`) | HTTP 201 with 2 borrowings; both `E2/E6` unavailable in fresh DB | Created 2 active borrowings atomically; both items unavailable | **Passed** | `DEF-02` | Fixed PostgreSQL 19 `xmin` row-version query | **Passed** (24/24) | `dotnet test` output |
| **TC6-U07** | `HistoryAndCrudTests` (xUnit + `WebApplicationFactory`) | HTTP 200 `S1` (active `E1`, returned `E3`), `S4` `[]`; missing 404 | Verified associations, statuses, `[]` for `S4`, and 404 for unknown | **Passed** | — | — | — | `dotnet test` output |
| **TC6-U08** | `HistoryAndCrudTests` (xUnit + `WebApplicationFactory`) | HTTP 200 `E1` (`S1` active), `E3` (`S1` returned), `E2` `[]`; missing 404 | Verified item history relationships, `[]` for `E2`, and 404 for unknown | **Passed** | — | — | — | `dotnet test` output |
| **TC6-U09** | `CatalogAndBorrowingTests` (xUnit + `WebApplicationFactory`) | HTTP 200 partial search, status filters, sorting, `[]`, ID tie-break | All search/filter/sort combinations and ID tie-breaks matched | **Passed** | — | — | — | `dotnet test` output |
| **TC6-U12** | `HistoryAndCrudTests` (xUnit + fresh `DbContext`) | HTTP 201 generated ID, `Location`, `eligible=true`; GET 200; durable row | Created `ST-500`, followed `Location` (200), verified in fresh DB | **Passed** | — | — | — | `dotnet test` output |
| **TC6-U13** | `HistoryAndCrudTests` (xUnit + fresh `DbContext`) | Search 200 (`S1` / `[]`); PUT updates fields; ID & history FKs intact | Search, PUT update, and foreign-key preservation verified | **Passed** | — | — | — | `dotnet test` output |
| **TC6-U14** | `HistoryAndCrudTests` (xUnit + fresh `DbContext`) | Restrict `S1` (200) -> issue 409 -> return `E1` (200) -> permit (200) -> issue 201 | Verified full restriction, return allowance, and re-enabled issue | **Passed** | `DEF-02` | Fixed PostgreSQL 19 `xmin` row-version query | **Passed** (24/24) | `dotnet test` output |
| **TC6-U15** | `HistoryAndCrudTests` (xUnit + fresh `DbContext`) | POST `EQ-008` -> 201 (`available=true`); duplicate `EQ-001` -> 409 | Created `EQ-008` cleanly; rejected duplicate `EQ-001` with 409 | **Passed** | — | — | — | `dotnet test` output |
| **TC6-U16** | `HistoryAndCrudTests` (xUnit + fresh `DbContext`) | Edit `E1` descriptive field -> 200; `IsAvailable` & history intact | Updated details without altering `IsAvailable=false` or history | **Passed** | — | — | — | `dotnet test` output |
| **TC6-E01** | `EdgeCaseIntegrationTests` (xUnit + direct PostgreSQL SQL) | Case/whitespace duplicates return 409; direct SQL duplicate rejected | API returned 409; direct PostgreSQL insert threw unique violation | **Passed** | — | — | — | `dotnet test` output |
| **TC6-E02** | `EdgeCaseIntegrationTests` (xUnit + fresh `DbContext`) | `S3+E2` (201, count 3); `S1+E2/E6` (201, count 3); `S3+E2/E6` (409, 0 writes) | Exact-limit checkouts succeeded; over-limit rejected atomically | **Passed** | `DEF-02` | Fixed PostgreSQL 19 `xmin` row-version query | **Passed** (24/24) | `dotnet test` output |
| **TC6-E03** | `EdgeCaseIntegrationTests` (xUnit + fresh `DbContext`) | 400 invalid JSON/fields/date; 404 missing/unknown; 405 wrong method; 409 conflict | All protocol status codes matched and DB remained unchanged | **Passed** | — | — | — | `dotnet test` output |
| **TC6-E04** | `EdgeCaseIntegrationTests` (`FaultInjectionInterceptor` + fresh DB) | Fault after write returns safe 500; fresh DB shows full rollback | Safe 500 returned; fresh DB confirmed zero writes and unchanged `E2/E6` | **Passed** | `DEF-02` | Fixed PostgreSQL 19 `xmin` row-version query | **Passed** (24/24) | `dotnet test` output |
| **TC6-E05** | `EdgeCaseIntegrationTests` (xUnit + direct PostgreSQL SQL) | First checkout 201; stale request 409; direct SQL active duplicate rejected | Stale checkout returned 409; direct SQL duplicate active row rejected | **Passed** | `DEF-02` | Fixed PostgreSQL 19 `xmin` row-version query | **Passed** (24/24) | `dotnet test` output |
| **TC6-E06** | `EdgeCaseIntegrationTests` (xUnit + fresh `DbContext`) | Clear optional -> 200 (`NULL` in DB); blank required/`isAvailable` -> 400; dup -> 409 | Optional fields cleared to `NULL`; protected/invalid edits returned 400 | **Passed** | — | — | — | `dotnet test` output |
| **TC6-E07** | `TransportAndPersistenceTests` (`E07a`, `E07b`, `E07c` + fresh DB) | `E07a`: transport error (no HTTP status); `E07b`: safe 500; `E07c`: unknown outcome, no retry, fresh DB verified | All three subcases (`E07a`, `E07b`, `E07c`) verified client behavior & DB state | **Passed** | — | — | — | `dotnet test` output |
| **TC6-E08** | `TransportAndPersistenceTests` (disposed contexts + host restart) | Persisted create/borrow/return survive disposed contexts & API host restart | Fresh connections and recreated host returned 200 with exact persisted state | **Passed** | `DEF-02` | Fixed PostgreSQL 19 `xmin` row-version query | **Passed** (24/24) | `dotnet test` output |
| **MA6-01** | Supervised manual UI run (`EquiBorrow.Api` + `EquiBorrow.UI`) | Responsive UI with loading indicator; clean recovery on API stop/restart | Window stayed responsive without crashing; displayed `"Cannot reach the EquiBorrow API at http://localhost:5000/. Check that the API is running, then retry."` with enabled Retry button and recovered cleanly on API restart | **Passed** | — | — | — | Avalonia UI manual acceptance session |
| **MA6-02** | Standalone API + OpenAPI + `EquiBorrow.UI` + source check | Standalone API/OpenAPI works; external mutation reflects in UI; zero `DbContext` in UI | Verified standalone `http://localhost:5000/openapi/v1.json` (OpenAPI 3.1.1) and `/api/v1/equipment`; external API changes reflected on UI refresh; `EquiBorrow.UI` has zero `DbContext` dependencies | **Passed** | — | — | — | Browser OpenAPI/API capture + `EquiBorrow.UI.csproj` |

### Defect and Regression Evidence Log

#### Defect `DEF-01`: Test Host Double-Seeding (`Expected: 7, Actual: 13`)
* **Defect ID and affected TC6 / UC / BR / API:** `DEF-01` — Affects `TC6-U01`, `TC6-U02`, `TC6-U04` / `UC-01`, `UC-02`, `UC-04` / `BR-05`–`07`, `BR-10`, `BR-14` / `API-01`, `API-14`.
* **Environment, deterministic data / `D`, reproduction:** Windows 11, .NET 10 SDK, PostgreSQL 19 (`equiborrow_test_<random>`), fixed clock `D = 2026-11-30`. Run `CatalogAndBorrowingTests.Catalog_returns_seeded_records_and_empty_list_without_changing_data` before test-host environment isolation.
* **Expected vs observed; likely layer and diagnostic evidence:** Expected `7` deterministic equipment records (`EQ-001`–`EQ-007`); observed `13` records (`EQ-104`, `eq-001`, `EQ-101`, etc.). **Layer:** Infrastructure / Test Hosting (`DatabaseInitializer` vs `TestDatabaseFixture`). When `WebApplicationFactory` booted `Program.cs`, `DatabaseInitializer.InitializeAsync()` inserted the 6 default sample records alongside `TestDataset.ResetAsync()`'s 7 test records.
* **Correction or reason unresolved; revision:** Updated `TestDatabaseFixture` and API startup so `Testing` host environments skip `DatabaseInitializer`'s default sample seed and replace `IDbContextFactory` with one explicitly bound to the fixture's disposable database, leaving `TestDataset.ResetAsync()` as the sole seed.
* **Targeted retest and broader regression results:** Targeted retest passed (`Expected: 7, Actual: 7`); full regression run passed `24/24` tests (`0 failed, 0 skipped`).
* **Fresh PostgreSQL readback / HTTP / UI / source evidence locations:** `tests/EquiBorrow.Tests/TestDatabaseFixture.cs`, `src/EquiBorrow.Api/Program.cs`, and `dotnet test` execution summary.

#### Defect `DEF-02`: PostgreSQL 19 `SELECT *` Omitting `xmin` System Column During Locking Queries (`500 InternalServerError`)
* **Defect ID and affected TC6 / UC / BR / API:** `DEF-02` — Affects `TC6-U03`, `TC6-U05`, `TC6-U06`, `TC6-U14`, `TC6-E02`, `TC6-E04`, `TC6-E05`, `TC6-E08` / `UC-03`, `UC-05`, `UC-06`, `UC-14` / `BR-08`–`16` / `API-10`, `API-11`, `API-12`.
* **Environment, deterministic data / `D`, reproduction:** Windows 11, .NET 10 SDK, PostgreSQL 19 (`equiborrow_test_<random>`), fixed clock `D = 2026-11-30`. Submit `POST /api/v1/borrowings` (`Single_checkout_returns_created_location_and_persists_with_fresh_context`).
* **Expected vs observed; likely layer and diagnostic evidence:** Expected HTTP `201 Created`; observed HTTP `500 InternalServerError`. **Layer:** Infrastructure / Persistence (`EfEquipmentRepository` / `EfStudentRepository` / `EfBorrowingRepository` raw SQL locking queries). PostgreSQL 19's `SELECT *` omits the hidden `xmin` system column required by EF Core's `UseXminAsConcurrencyToken()` row-version mapping, causing materialization failure during `FOR UPDATE` locking queries.
* **Correction or reason unresolved; revision:** Updated the raw `FOR UPDATE` locking queries in the EF repositories to explicitly project `"xmin"` alongside the entity columns so EF Core materializes row versions cleanly on PostgreSQL 19.
* **Targeted retest and broader regression results:** Targeted checkout retest passed (`201 Created` + fresh DB readback); full regression suite passed `24/24` tests (`0 failed, 0 skipped`).
* **Fresh PostgreSQL readback / HTTP / UI / source evidence locations:** `src/EquiBorrow.Infrastructure/Repositories/` and `dotnet test` execution summary (`24 passed, 0 failed`).

### Demonstration and Acceptance Checklist
- [x] All 22 automated objectives (`24` xUnit methods) and `API-01`–`API-16` have identifiable assertions and passing execution results.
- [x] Isolated fixtures, genuine PostgreSQL 19 constraints, independent rollback readback, automated fresh-connection checks, and host restart verification are demonstrated.
- [x] `MA6-01` and `MA6-02` show responsive desktop behavior and the independent API/HTTP boundary.
- [x] Defects (`DEF-01`, `DEF-02`), corrections, and retests are honestly recorded.
- [x] Traceability, baseline/final revision (`lab6-submitted`), README, and evidence are complete.
