#import "common.h"
#include "profile.h"
#include <arpa/inet.h>
#include <errno.h>
#include <fcntl.h>
#include <mach-o/dyld.h>
#include <sys/un.h>
#include <sys/socket.h>
#include <sys/wait.h>
#include <sys/file.h>
#include <spawn.h>
#include <signal.h>
#include <limits.h>
#include "update.h"

// The daemon runs outside the user's login session. Select the System
// file-based keychain explicitly and never prompt from a headless job.
static int item(BOOL erase,NSData *value,NSData **result){
    SecKeychainRef kc=NULL;
    SecKeychainItemRef ref=NULL;
    SecKeychainSetUserInteractionAllowed(0);
    int rc=SecKeychainOpen("/Library/Keychains/System.keychain",&kc);
    if(rc||!kc)return 1;
    uint32_t size=0;void *data=NULL;
    rc=SecKeychainFindGenericPassword(kc,sizeof(SERVICE)-1,SERVICE,sizeof(ITEM)-1,ITEM,
        result?&size:NULL,result?&data:NULL,&ref);
    if(result && !rc){
        if(!data||!size||size>8192)rc=1;
        else *result=[NSData dataWithBytes:data length:size];
    }
    if(data)SecKeychainItemFreeContent(NULL,data);
    if(erase){
        if(!rc && ref)rc=SecKeychainItemDelete(ref);
        else if(rc==errSecItemNotFound)rc=0;
    }else if(value){
        if(!rc && ref)rc=SecKeychainItemModifyAttributesAndData(ref,NULL,(uint32_t)[value length],[value bytes]);
        else if(rc==errSecItemNotFound)
            rc=SecKeychainAddGenericPassword(kc,sizeof(SERVICE)-1,SERVICE,sizeof(ITEM)-1,ITEM,
                (uint32_t)[value length],[value bytes],NULL);
    }
    if(ref)CFRelease(ref);
    CFRelease(kc);return rc;
}
NSDictionary *secrets(void){
    NSData *v=nil;
    if(item(NO,nil,&v)!=0)return nil;
    return decode(v);
}
static int launch(const char *action){
    pid_t pid;int status;
    char *const args[]={"/bin/launchctl",(char *)action,"system",PLIST,NULL};
    char *const target[]={"/bin/launchctl",(char *)action,"system/" LABEL,NULL};
    char *const env[]={"PATH=/usr/bin:/bin:/usr/sbin:/sbin",NULL};
    posix_spawn_file_actions_t io;
    if(posix_spawn_file_actions_init(&io))return -1;
    int rc=posix_spawn_file_actions_addopen(&io,STDOUT_FILENO,"/dev/null",O_WRONLY,0);
    if(!rc)rc=posix_spawn_file_actions_addopen(&io,STDERR_FILENO,"/dev/null",O_WRONLY,0);
    if(!rc)rc=posix_spawn(&pid,args[0],&io,NULL,!strcmp(action,"bootstrap")?args:target,env);
    posix_spawn_file_actions_destroy(&io);
    if(rc)return -1;
    while(waitpid(pid,&status,0)<0)if(errno!=EINTR)return -1;
    return WIFEXITED(status)?WEXITSTATUS(status):-1;
}
// Only known "no service" results count as unloaded. Unknown errors abort
// the operation before replacing or removing any active task files.
static int stopJob(BOOL removing){
    int result=launch("print");
    if(result==ESRCH||result==113)return 0;
    // A partial uninstall may leave a loaded job without its plist. Address
    // that job by its exact label. An upgrade needs rollback files first.
    if(result!=0||(!removing&&(access(PLIST,F_OK)||access(TOOL,F_OK)))||launch("bootout"))return -1;
    return 1;
}
static BOOL safeDir(void){
    struct stat st;
    return lstat(BASE,&st)==0 && S_ISDIR(st.st_mode)&&st.st_uid==0&&!(st.st_mode&0022);
}
// Only a root process can receive the payload. The socket name carries no secrets.
static NSData *receive(const char *path){
    struct sockaddr_un sa={0};
    if(!path||strncmp(path,"/private/tmp/szu.",17)||strlen(path)>=sizeof sa.sun_path)return nil;
    sa.sun_family=AF_UNIX;sa.sun_len=sizeof sa;strcpy(sa.sun_path,path);
    int fd=socket(AF_UNIX,SOCK_STREAM,0);
    if(fd<0)return nil;
    struct timeval timeout={8,0};setsockopt(fd,SOL_SOCKET,SO_RCVTIMEO,&timeout,sizeof timeout);
    if(connect(fd,(struct sockaddr *)&sa,sizeof sa)){close(fd);return nil;}
    char buf[8193];size_t used=0;ssize_t n;
    while((n=read(fd,buf+used,sizeof buf-used))>0){used+=(size_t)n;if(used==sizeof buf)break;}
    close(fd);
    return n==0 && used && used<sizeof buf?[NSData dataWithBytes:buf length:used]:nil;
}
static BOOL put(const char *path,NSData *data,mode_t perm){
    if(!data)return NO;
    if(![data writeToFile:S(path) atomically:YES])return NO;
    return chmod(path,perm)==0;
}
static BOOL restore(const char *path,NSData *old,mode_t perm){
    return old?put(path,old,perm):(unlink(path)==0||errno==ENOENT);
}
static BOOL ordinaryOrAbsent(const char *path){
    struct stat st;
    if(lstat(path,&st))return errno==ENOENT;
    return S_ISREG(st.st_mode)&&st.st_uid==0&&!(st.st_mode&0022)&&st.st_nlink==1;
}
static BOOL safeFiles(void){
    const char *paths[]={NETFILE,PLIST,STATUS,JOURNAL,TOOL,TOOL ".prior",TOOL ".new",BASE "/.lock",NULL};
    for(int n=0;paths[n];n++)if(!ordinaryOrAbsent(paths[n]))return NO;
    return YES;
}
static int configure(const char *socketPath){
    NSData *input=receive(socketPath);
    NSDictionary *config=decode(input);
    // This helper runs only at the installed path. No upgrade or toggle
    // can fall through to the credential replacement path.
    if(!config||GET(config,@"mode"))return 11;
    NSString *nic=textval(config,@"nic"),*user=textval(config,@"user"),*pw=textval(config,@"password");
    NSString *binding=textval(config,@"binding");LinkBinding selected;
    if(!boundedText(binding)||!bindingParse(UTF(binding),0,&selected)||
       !verifyLinkSelection(binding,nic,textval(config,@"ip"))||!boundedText(user)||!boundedText(pw))return 11;
    NSData *v=JSON((@{@"user":user,@"password":pw}));
    NSDictionary *job=@{@"Label":@LABEL,@"ProgramArguments":@[@TOOL,@"--tick"],
        @"RunAtLoad":@YES,@"StartInterval":NUM(60),@"ProcessType":@"Background",
        @"AssociatedBundleIdentifiers":@[@"io.szunet.reconnect.app"]};
    NSData *plist=[NSPropertyListSerialization dataWithPropertyList:job format:100 options:0 error:NULL];
    if(!plist || !v)return 12;
    NSData *oldCred=nil;
    int kr=item(NO,nil,&oldCred);
    if(kr!=0 && kr!=errSecItemNotFound)return 13;
    NSData *oldNIC=[NSData dataWithContentsOfFile:@NETFILE];
    NSData *oldPlist=[NSData dataWithContentsOfFile:@PLIST];
    NSData *oldStatus=[NSData dataWithContentsOfFile:@STATUS];
    if((!oldPlist&&!access(PLIST,F_OK))||(!oldNIC&&!access(NETFILE,F_OK))||
       (!oldStatus&&!access(STATUS,F_OK)))return 14;
    NSDictionary *previous=decode(oldCred);
    BOOL same=oldCred && EQ(textval(previous,@"user"),user) && EQ(textval(previous,@"password"),pw);
    BOOL enabled=bindingMode(&selected)!=2&&integerField(config,@"protect")&&VAL(config,@"protect")==1;
    NSData *nextStatus=configuredState(decode(oldStatus),same,[oldNIC isEqualToData:DATA(binding)],enabled);
    NSMutableDictionary *marked=[decode(nextStatus) mutableCopy];
    marked[@"link"]=NUM(bindingMode(&selected));marked[@"version"]=NUM(170);marked[@"completed"]=@0;nextStatus=JSON(marked);
    if(!validState(decode(nextStatus)))return 14;
    int code=13;
    if(!item(NO,v,NULL)){
        NSDictionary *readback=secrets();
        if(EQ(textval(readback,@"user"),user)&&EQ(textval(readback,@"password"),pw)){
            code=14;
            if(verifyLinkSelection(binding,nic,textval(config,@"ip"))&&put(NETFILE,DATA(binding),0600)&&put(PLIST,plist,0644)&&put(STATUS,nextStatus,0644)){
                if(!launch("print")||!launch("bootstrap"))return 0;
                code=15;
            }
        }
        if(oldCred?item(NO,oldCred,NULL):item(YES,nil,NULL))code=26;
    }
    if(!restore(NETFILE,oldNIC,0600))code=26;
    if(!restore(STATUS,oldStatus,0644))code=26;
    if(!restore(PLIST,oldPlist,0644))code=26;
    return code;
}
// A validated, root-owned backup remains until the new worker records
// its first completed tick. Never unload a healthy job to swap its file.
static int invokeInstalled(const char *socketPath){
    char *const args[]={TOOL,socketPath?"--configure":"--verify-upgrade",(char *)socketPath,NULL};
    char *const env[]={"PATH=/usr/bin:/bin:/usr/sbin:/sbin","HOME=/var/root",NULL};
    pid_t pid;int status=0;
    if(posix_spawn(&pid,TOOL,NULL,NULL,args,env))return 23;
    pid_t p;do{p=waitpid(pid,&status,0);}while(p<0&&errno==EINTR);
    return p==pid&&WIFEXITED(status)?WEXITSTATUS(status):23;
}
static int verifyUpgrade(void){
    NSString *nic=STR([NSData dataWithContentsOfFile:@NETFILE]);
    LinkBinding stored;
    if(!validState(state())||!boundedText(nic)||!bindingParse(UTF(nic),0,&stored)||access(PLIST,F_OK))return 14;
    NSDictionary *cred=secrets();
    return boundedText(textval(cred,@"user"))&&boundedText(textval(cred,@"password"))?0:13;
}
static int toggleGuard(const char *socketPath){
    NSDictionary *config=decode(receive(socketPath)),*d=state();
    if(!validState(d)||!integerField(d,@"version")||VAL(d,@"version")!=170||
       !EQ(textval(config,@"mode"),@"toggle")||access(PLIST,F_OK)||access(TOOL,F_OK))return 14;
    Protection g=protection(d);
    if(!integerField(config,@"expected")||VAL(config,@"expected")!=g.enabled)return 14;
    if(!integerField(config,@"protect")||VAL(config,@"protect")<0||VAL(config,@"protect")>1)return 11;
    // Disabling protection never requires a keychain read.
    if(VAL(config,@"protect")){
        NSString *binding=STR([NSData dataWithContentsOfFile:@NETFILE]);LinkBinding current;
        if(!boundedText(binding)||!bindingParse(UTF(binding),0,&current)||bindingMode(&current)==2)return 14;
        int rc=invokeInstalled(NULL);if(rc)return rc;
    }
    g.enabled=VAL(config,@"protect");dropBaseline(&g);
    NSMutableDictionary *next=[withGuard(d,g) mutableCopy];
    next[@"guardReason"]=@0;
    return validState(next)&&put(STATUS,JSON(next),0644)?0:14;
}
static int stageWorker(const char *socketPath,BOOL upgrade){
    char me[PATH_MAX];uint32_t cap=sizeof me;
    if(_NSGetExecutablePath(me,&cap))return 22;
    NSData *binary=[NSData dataWithContentsOfFile:S(me)];
    if(binary.length<4096)return 22;
    BOOL prior=!access(TOOL ".prior",F_OK);
    // Recover the missing-file interval left only by older installers.
    if(prior&&access(TOOL,F_OK)){
        if(!upgrade||rename(TOOL ".prior",TOOL))return 26;
        prior=NO;
        if(launch("print")&&launch("bootstrap"))return 15;
    }
    BOOL old=!access(TOOL,F_OK);
    NSData *current=old?[NSData dataWithContentsOfFile:@TOOL]:nil;
    if(old&&current.length<4096)return 22;
    if(!upgrade&&old){
        if(![current isEqualToData:binary])return 27;
        if(prior)return 28;
        return invokeInstalled(socketPath);
    }
    if(upgrade){
        NSDictionary *d=state();
        if(!old||access(PLIST,F_OK)||!validState(d))return 14;
        if(integerField(d,@"version")&&VAL(d,@"version")>170)return 27;
        if([current isEqualToData:binary]){
            int rc=invokeInstalled(NULL);
            if(rc)return rc;
            return !launch("print")||!launch("bootstrap")?0:15;
        }
        // Only replace a stale prior after the current binary was confirmed.
        if(prior&&!completedWorker(d)){
            NSData *backup=[NSData dataWithContentsOfFile:@TOOL ".prior"];
            if(![current isEqualToData:backup]){
                // A 1.6.0 install may have left a prior file after swapping
                // successfully. Validate the active worker using its status.
                if(!integerField(d,@"version")||(VAL(d,@"version")!=160&&!(VAL(d,@"version")==161&&VAL(d,@"completed")==1))||
                   VAL(d,@"code")==9||VAL(d,@"code")==20||launch("print"))return 28;
            }
        }
    }else if(!access(PLIST,F_OK)||prior)return 26;
    if(!put(TOOL ".new",binary,0700)){unlink(TOOL ".new");return 22;}
    if(old&&!put(TOOL ".prior",current,0700)){unlink(TOOL ".new");return 22;}
    // The canonical path always names either the new or the previous executable.
    if(rename(TOOL ".new",TOOL)){
        unlink(TOOL ".new");
        if(old)unlink(TOOL ".prior");
        return 22;
    }
    int rc=invokeInstalled(socketPath);
    if(!rc&&upgrade&&launch("print")&&launch("bootstrap"))rc=15;
    if(rc){
        if(old){if(rename(TOOL ".prior",TOOL))return 26;}
        else if(unlink(TOOL))return 26;
    }
    return rc;
}
static int setup(const char *socketPath,BOOL upgrade,BOOL toggle){
    if(mkdir(BASE,0755)&&errno!=EEXIST)return 20;
    if(!safeDir()||!safeFiles()||chmod(BASE,0755))return 20;
    int lock=open(BASE "/.lock",O_CREAT|O_NOFOLLOW|O_RDWR|O_CLOEXEC,0600);
    if(lock<0||flock(lock,LOCK_EX|LOCK_NB))return 21;
    int rc=!safeDir()||!safeFiles()?20:toggle?toggleGuard(socketPath):stageWorker(socketPath,upgrade);
    close(lock);return rc;
}
static int removeJob(void){
    // Allow an interrupted removal to resume even when the plist, binary
    // or directory has already been deleted. Never recursively delete BASE.
    if(mkdir(BASE,0755)&&errno!=EEXIST)return 20;
    if(!safeDir()||!safeFiles())return 20;
    int lock=open(BASE "/.lock",O_CREAT|O_NOFOLLOW|O_RDWR|O_CLOEXEC,0600);
    if(lock<0||flock(lock,LOCK_EX|LOCK_NB))return 21;
    NSData *plist=[NSData dataWithContentsOfFile:@PLIST];
    if(!plist&&!access(PLIST,F_OK))return 17;
    int stopped=stopJob(YES);
    if(stopped<0)return 25;
    if(unlink(PLIST)&&errno!=ENOENT)return stopped&&launch("bootstrap")?26:17;
    if(item(YES,nil,NULL)){
        if((plist&&!put(PLIST,plist,0644))||
           (stopped&&(!plist||access(TOOL,F_OK)||launch("bootstrap"))))return 26;
        return 16;
    }
    const char *paths[]={STATUS,JOURNAL,NETFILE,TOOL ".new",TOOL ".prior",TOOL,NULL};
    int rc=0;
    for(int i=0;paths[i];i++)if(unlink(paths[i])&&errno!=ENOENT)rc=17;
    if(!rc&&unlink(BASE "/.lock")&&errno!=ENOENT)rc=17;
    if(!rc&&rmdir(BASE)&&errno!=ENOENT)rc=17;
    close(lock);
    return rc;
}
int control(int argc,char **argv){
    if(geteuid()!=0)return 77;
    umask(0022);
    if(argc==3&&!strcmp(argv[1],"--install"))return setup(argv[2],NO,NO);
    if(argc==2&&!strcmp(argv[1],"--upgrade"))return setup(NULL,YES,NO);
    if(argc==3&&!strcmp(argv[1],"--toggle"))return setup(argv[2],NO,YES);
    if(argc==2&&!strcmp(argv[1],"--verify-upgrade")&&safeDir()&&safeFiles())return verifyUpgrade();
    if(argc==3&&!strcmp(argv[1],"--configure")&&safeDir()&&safeFiles())return configure(argv[2]);
    if(argc==2&&!strcmp(argv[1],"--remove"))return removeJob();
    if(argc==2&&!strcmp(argv[1],"--tick")&&safeDir()&&safeFiles()){
        int lock=open(BASE "/.lock",O_NOFOLLOW|O_RDWR|O_CLOEXEC);
        if(lock<0||flock(lock,LOCK_EX))return 21;
        struct stat locked,active;
        if(fstat(lock,&locked)||lstat(BASE "/.lock",&active)||
           locked.st_dev!=active.st_dev||locked.st_ino!=active.st_ino||
           !safeDir()||!safeFiles()||access(PLIST,F_OK))return 20;
        BOOL pending=!access(TOOL ".prior",F_OK);
        if(pending){
            int check=verifyUpgrade();
            if(check){
                // Do not give an older worker a corrupt/unreadable state.
                if(check==13&&rename(TOOL ".prior",TOOL))return 26;
                return check;
            }
        }
        int status=tick();
        if(pending){
            if(status==31){if(rename(TOOL ".prior",TOOL))return 26;}
            else if(completedWorker(state())&&unlink(TOOL ".prior"))return 17;
        }
        close(lock);
        return status==31?31:0;
    }
    return 64;
}
