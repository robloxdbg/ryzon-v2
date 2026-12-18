namespace RyzonRCC.Protocol;

             
                                                                                                  
                                                                                                   
                                                                                                    
              
public static class DebugFlags
{
    public static bool On(string name)
    {
        if (Environment.GetEnvironmentVariable(name) == "1") return true;
        try
        {
            return File.Exists(Path.Combine(AppContext.BaseDirectory, name + ".flag"));
        }
        catch
        {
            return false;
        }
    }
}
