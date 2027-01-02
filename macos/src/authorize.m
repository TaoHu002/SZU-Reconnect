#import "common.h"
#include <sys/socket.h>
#include <sys/un.h>
#include <sys/poll.h>
#include <errno.h>
#include <pthread.h>
#include <signal.h>

typedef struct {int server;const void *bytes;size_t count;int cancel;} Channel;
static void *deliver(void *arg){
    Channel *channel=arg;
    struct pollfd fds[2]={{channel->server,POLLIN,0},{channel->cancel,POLLIN,0}};
    if(poll(fds,2,180000)<=0 || fds[1].revents || !(fds[0].revents&POLLIN))return NULL;
    int peer=accept(channel->server,NULL,NULL);
    if(peer<0)return NULL;
    uid_t uid;gid_t gid;
    if(!getpeereid(peer,&uid,&gid)&&uid==0){
        struct timeval seconds={5,0};
        setsockopt(peer,SOL_SOCKET,SO_SNDTIMEO,&seconds,sizeof seconds);
        const char *p=channel->bytes;size_t n=channel->count;
        while(n){
            ssize_t sent=write(peer,p,n);
            if(sent<0&&errno==EINTR)continue;
            if(sent<=0)break;
            p+=sent;n-=sent;
        }
    }
    close(peer);return NULL;
}
static NSString *quote(NSString *s){
    return F(@"'%@'",[s stringByReplacingOccurrencesOfString:@"'" withString:@"'\\''"]);
}
static BOOL authorize(NSString *tool,NSString *args){
    if(!tool||[tool containsString:@"\n"]||[tool containsString:@"\r"])return NO;
    NSString *command=F(@"%@ %@",quote(tool),args);
    command=[command stringByReplacingOccurrencesOfString:@"\\" withString:@"\\\\"];
    command=[command stringByReplacingOccurrencesOfString:@"\"" withString:@"\\\""];
    NSString *script=F(@"do shell script \"%@\" with administrator privileges",command);
    NSAppleScript *run=[[NSAppleScript alloc] initWithSource:script];
    NSDictionary *err=nil;
    id reply=[run executeAndReturnError:&err];
    if(reply)return YES;
    long long nr=VAL(err,@"NSAppleScriptErrorNumber");
    if(nr!=-128){
        NSAlert *a=[NSAlert new];
        [a setMessageText:@"操作未完成"];
        NSString *why=@"请确认应用已移到“应用程序”，且你有管理员权限。";
        if(nr==13||nr==16)why=@"系统钥匙串无法访问。请先在现场确认原后台状态，如需重新配置，请保留原版应用并核对钥匙串权限。";
        if(nr==15)why=@"系统未能加载后台任务。请检查“系统设置”中的后台项目权限。";
        if(nr==11)why=@"后台无法核实网络或账号信息。请检查所选接口、网关和 Wi-Fi 定位权限。后台读不到无线网络名称时，无法启用无线重连。";
        if(nr==21)why=@"后台正在检查网络，请等本次检查结束后重试。";
        if(nr==25)why=@"无法确认后台任务已停止，未继续更换配置。请检查系统后台项目权限。";
        if(nr==27)why=@"安装包与后台版本不同。请先到连接概览选择“保留配置更新后台”。";
        if(nr==28)why=@"新版后台尚未通过首次检查，请稍等一轮。未替换当前配置。";
        if(nr==26)why=@"未能确认旧配置已完整恢复。请先现场核对钥匙串及后台任务，暂勿依赖无人值守。";
        if(nr==20)why=@"安装目录或文件权限异常。请核实系统安装目录及其所有者。";
        if(nr==14||nr==22||nr==23)why=@"后台组件或状态文件写入失败。请检查磁盘空间和安装目录。";
        if(nr==17)why=@"未能清理所有程序文件。请检查后台任务和安装目录是否仍存在。";
        [a setInformativeText:F(@"%@\n错误代码 %lld",why,nr)];[a runModal];
    }
    return NO;
}
BOOL admin(BOOL remove,NSData *payload){
    // Remove via the current, bundled helper. A partial uninstall may have
    // already removed the old executable or its launchd property list.
    NSString *helper=[[[NSBundle mainBundle] bundlePath] stringByAppendingString:@"/Contents/Helpers/SZUReconnectService"];
    if(remove)return authorize(helper,@"--remove");
    if(!payload||![payload length]||[payload length]>8192)return NO;
    NSString *mode=textval(decode(payload),@"mode");
    if(EQ(mode,@"upgrade"))return authorize(helper,@"--upgrade");
    char folder[]="/private/tmp/szu.XXXXXXXX";
    if(!mkdtemp(folder))return NO;
    struct sockaddr_un sa={0};sa.sun_family=AF_UNIX;sa.sun_len=sizeof sa;
    snprintf(sa.sun_path,sizeof sa.sun_path,"%s/config",folder);
    int server=socket(AF_UNIX,SOCK_STREAM,0),stop[2]={-1,-1};
    BOOL ok=NO;
    if(server>=0 && !bind(server,(struct sockaddr *)&sa,sizeof sa) && !listen(server,1)&&!pipe(stop)){
        pthread_t thread;
        __attribute__((objc_precise_lifetime)) NSData *hold=payload;
        Channel ctx={server,[hold bytes],[hold length],stop[0]};
        if(!pthread_create(&thread,NULL,deliver,&ctx)){
            ok=authorize(helper,F(@"%@ %@",EQ(mode,@"toggle")?@"--toggle":@"--install",quote(S(sa.sun_path))));
            write(stop[1],"x",1);
            pthread_join(thread,NULL);
        }
        close(stop[0]);close(stop[1]);
    }
    if(server>=0)close(server);
    unlink(sa.sun_path);rmdir(folder);
    return ok;
}
