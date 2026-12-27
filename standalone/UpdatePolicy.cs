using System;
internal static class UpdatePolicy
{
    internal static bool MayCheck(bool deferGaming,bool gameRunning)=>!deferGaming||!gameRunning;
    internal static bool MayInstall(bool automatic,bool immediate,bool idle,bool deferGaming,bool gameRunning)
        =>automatic&&(immediate||idle)&&MayCheck(deferGaming,gameRunning);
    internal static string SelfTest()
    {
        for(int flags=0;flags<32;flags++)
        {
            bool automatic=(flags&1)!=0,immediate=(flags&2)!=0,idle=(flags&4)!=0,defer=(flags&8)!=0,game=(flags&16)!=0;
            bool expected=automatic&&(immediate||idle)&&!(defer&&game);
            if(MayInstall(automatic,immediate,idle,defer,game)!=expected||MayCheck(defer,game)==(defer&&game))
                throw new InvalidOperationException("Update settings combination failed: "+flags);
        }
        return "All 32 update preference combinations passed, including immediate installation while gaming when not deferred, idle-only mode and disabled automatic install.";
    }
}
