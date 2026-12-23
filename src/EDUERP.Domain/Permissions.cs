namespace EDUERP.Domain;

public static class PermissionActions
{
    public const string Read="read";
    public const string Create="create";
    public const string Update="update";
    public const string Delete="delete";
    public const string Approve="approve";
    public static readonly string[] All=[Read,Create,Update,Delete,Approve];
}
