namespace Shared;

//[JsonConverter(typeof(JsonStringEnumConverter))]  //kann vielleicht nuetzlich sein, fuer Consistency zwischen Producer und Consumer; nicht implementiert, um Fehlerquellen zu vermeiden
public enum DocumentAction
{
    Created,
    Updated,
    Deleted,
    Convert
}