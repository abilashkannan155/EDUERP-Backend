namespace EDUERP.Infrastructure.Payroll;

public sealed record StatutoryRule(string Code,decimal EmployeeRate,decimal EmployerRate,decimal? WageCeiling,decimal EmployeeFixed=0,decimal EmployerFixed=0);
public sealed record StatutoryContribution(string Code,decimal EmployeeAmount,decimal EmployerAmount,decimal ContributionBase);
public sealed record StatutoryPayrollResult(decimal Gross,decimal NetBeforeIncomeTax,IReadOnlyList<StatutoryContribution> Contributions,decimal EmployerCost);

public static class StatutoryPayrollCalculator
{
    public static StatutoryPayrollResult Calculate(decimal gross,IReadOnlyList<StatutoryRule> rules)
    {
        if(gross<0)throw new ArgumentOutOfRangeException(nameof(gross));
        var items=new List<StatutoryContribution>();
        foreach(var rule in rules)
        {
            if(string.IsNullOrWhiteSpace(rule.Code)||rule.EmployeeRate<0||rule.EmployeeRate>1||rule.EmployerRate<0||rule.EmployerRate>1||rule.EmployeeFixed<0||rule.EmployerFixed<0||rule.WageCeiling<0)
                throw new ArgumentException("Statutory rule contains an invalid rate, fixed amount or wage ceiling.",nameof(rules));
            var basis=rule.WageCeiling is null?gross:Math.Min(gross,rule.WageCeiling.Value);
            var employee=Math.Round(basis*rule.EmployeeRate+rule.EmployeeFixed,2,MidpointRounding.AwayFromZero);
            var employer=Math.Round(basis*rule.EmployerRate+rule.EmployerFixed,2,MidpointRounding.AwayFromZero);
            items.Add(new StatutoryContribution(rule.Code,employee,employer,basis));
        }
        var deductions=items.Sum(x=>x.EmployeeAmount);
        var employerShare=items.Sum(x=>x.EmployerAmount);
        return new StatutoryPayrollResult(gross,Math.Max(0,gross-deductions),items,gross+employerShare);
    }
}
