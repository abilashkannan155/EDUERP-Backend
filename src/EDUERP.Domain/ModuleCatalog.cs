namespace EDUERP.Domain;

public sealed record ModuleDefinition(string Code,string Name,string Resource,string Domain);
public static class ModuleCatalog
{
    public static readonly IReadOnlyList<ModuleDefinition> All =
    [
        new("EDU-001","Institution Setup","institutions","Institution"),
        new("EDU-002","Website & CMS","website/pages","Institution"),
        new("EDU-003","User Management","users","Identity"),
        new("EDU-004","Role & Permission Management","roles","Identity"),
        new("EDU-005","Admissions","admissions","Admissions"),
        new("EDU-006","Student Management","students","Student"),
        new("EDU-007","Guardian Management","guardians","Student"),
        new("EDU-008","Employee Management","employees","HRMS"),
        new("EDU-009","HRMS","hrms","HRMS"),
        new("EDU-010","Academic Management","academics","Academic"),
        new("EDU-011","Timetable","timetables","Academic"),
        new("EDU-012","Attendance","attendance","Academic"),
        new("EDU-013","QR Attendance","attendance/qr-tokens","Academic"),
        new("EDU-014","Examinations","exams","Academic"),
        new("EDU-015","Results & Moderation","results","Academic"),
        new("EDU-016","Assignments","assignments","Learning"),
        new("EDU-017","Laboratory","laboratories","Learning"),
        new("EDU-018","Inventory","inventory","Operations"),
        new("EDU-019","Fees & Finance","fees","Finance"),
        new("EDU-020","Payroll","payroll","Finance"),
        new("EDU-021","Communications","communications","Communication"),
        new("EDU-022","Notifications","notifications","Communication"),
        new("EDU-023","Certificates","certificates","Communication"),
        new("EDU-024","Documents","documents","Governance"),
        new("EDU-025","Approvals & Workflows","workflows","Governance"),
        new("EDU-026","Academic Calendar","academic-calendar","Academic Community"),
        new("EDU-027","Student Transfers","student-transfers","Academic Community"),
        new("EDU-028","Alumni","alumni","Academic Community"),
        new("EDU-029","Complaints & Grievances","complaints","Governance"),
        new("EDU-030","Library","library","Academic Community"),
        new("EDU-031","Transport","transport","Operations"),
        new("EDU-032","Assets","assets","Operations"),
        new("EDU-033","Placements","placements","Operations"),
        new("EDU-034","Backup & Recovery","backup/jobs","Platform"),
        new("EDU-035","Reports","reports","Analytics"),
        new("EDU-036","Audit","audit/events","Governance"),
        new("EDU-037","Analytics","analytics","Analytics"),
        new("EDU-038","Student Development","student-development","Student"),
        new("EDU-039","Teacher Evaluation","teacher-evaluations","Academic"),
        new("EDU-040","Physical Education","physical-education","Activities"),
        new("EDU-041","Sports & Competitions","sports","Activities"),
        new("EDU-042","Educational Visits","educational-visits","Activities"),
        new("EDU-043","Industry Visits","industry-visits","Activities"),
        new("EDU-044","Student Interventions","interventions","Student")
    ];
    public static ModuleDefinition Get(string code)=>All.FirstOrDefault(x=>x.Code.Equals(code,StringComparison.OrdinalIgnoreCase))??throw new KeyNotFoundException($"Unknown EDU module code: {code}");
}
