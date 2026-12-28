#import "common.h"
#include <signal.h>

static NSColor *rgb(int col){
    return [NSColor colorWithSRGBRed:((col>>16)&255)/255.0 green:((col>>8)&255)/255.0
                                blue:(col&255)/255.0 alpha:1];
}
static NSRect box(double x,double y,double w,double h){return NSMakeRect(x,584-y-h,w,h);}
static NSString *descriptionFor(long long code){
    switch(code){
        case 0:return @"已在线";
        case 1:return @"已重连";
        case 9:return @"准备首次检查";
        case 10:return @"等待所选网卡连接";
        case 12:return @"无法确认认证状态";
        case 13:return @"暂时无法核实认证服务";
        case 14:return @"请查看深大认证页面";
        case 20:return @"正在重连";
        case 21:case 22:return @"等待重试";
        case 23:return @"已暂停，请手动登录";
        case 24:return @"无法读取系统钥匙串";
        case 48:return @"状态异常，已暂停登录";
        default:return @"等待检查";
    }
}
#ifdef BRIDGE
@interface Controller:NSObject
#else
@interface Controller:NSObject <NSApplicationDelegate,NSWindowDelegate>
#endif
{
    NSWindow *window;NSView *root;NSTextField *account,*hint,*status,*foot;
    NSSecureTextField *pass,*again;
    NSPopUpButton *cards;
    NSButton *save,*refresh,*remove,*detect;
    NSArray *available;NSString *pendingNIC,*pendingIP;
    BOOL busy;
}
@end

@implementation Controller
-(NSTextField *)label:(NSString *)s x:(int)x y:(int)y width:(int)w height:(int)h size:(double)size color:(int)color bold:(BOOL)bold{
    NSTextField *v=[NSTextField labelWithString:s];
    [v setFrame:box(x,y,w,h)];[v setFont:bold?[NSFont boldSystemFontOfSize:size]:[NSFont systemFontOfSize:size]];
    [v setTextColor:color==0x182342?[NSColor labelColor]:color==0x596984||color==0x65748e?[NSColor secondaryLabelColor]:rgb(color)];[v setLineBreakMode:4];[root addSubview:v];return v;
}
-(NSButton *)button:(NSString *)s action:(SEL)action frame:(NSRect)r{
    NSButton *v=[NSButton buttonWithTitle:s target:self action:action];
    [v setBezelStyle:1];[v setFrame:r];[root addSubview:v];return v;
}
-(NSTextField *)field:(NSString *)title prompt:(NSString *)placeholder y:(int)y secure:(BOOL)secure{
    [self label:title x:419 y:y width:320 height:21 size:14 color:0x182342 bold:YES];
    NSRect r=box(421,y+25,394,36);
    NSTextField *v=secure?[[NSSecureTextField alloc] initWithFrame:r]:[[NSTextField alloc] initWithFrame:r];
    [v setControlSize:3];[v setFont:[NSFont systemFontOfSize:15]];
    [v setPlaceholderString:placeholder];[v setBezelStyle:1];
    [v setEditable:YES];[v setSelectable:YES];[v setBezeled:YES];
    [v setAccessibilityLabel:title];[v setFrame:r];[root addSubview:v];return v;
}
-(void)applicationDidFinishLaunching:(id)notification{
    NSMenu *bar=[[NSMenu alloc] initWithTitle:@""];
    NSMenu *appMenu=[[NSMenu alloc] initWithTitle:@"SZU Reconnect"];
    [[bar addItemWithTitle:@"SZU Reconnect" action:NULL keyEquivalent:@""] setSubmenu:appMenu];
    [appMenu addItemWithTitle:@"退出 SZU Reconnect" action:@selector(terminate:) keyEquivalent:@"q"];
    NSMenu *network=[[NSMenu alloc] initWithTitle:@"网络"];
    [[bar addItemWithTitle:@"网络" action:NULL keyEquivalent:@""] setSubmenu:network];
    [[network addItemWithTitle:@"立即检测" action:@selector(inspect:) keyEquivalent:@"d"] setTarget:self];
    [[network addItemWithTitle:@"刷新网卡" action:@selector(refresh:) keyEquivalent:@"r"] setTarget:self];
    NSMenu *edit=[[NSMenu alloc] initWithTitle:@"编辑"];
    [[bar addItemWithTitle:@"编辑" action:NULL keyEquivalent:@""] setSubmenu:edit];
    [edit addItemWithTitle:@"撤销" action:@selector(undo:) keyEquivalent:@"z"];
    [edit addItemWithTitle:@"剪切" action:@selector(cut:) keyEquivalent:@"x"];
    [edit addItemWithTitle:@"拷贝" action:@selector(copy:) keyEquivalent:@"c"];
    [edit addItemWithTitle:@"粘贴" action:@selector(paste:) keyEquivalent:@"v"];
    [edit addItemWithTitle:@"全选" action:@selector(selectAll:) keyEquivalent:@"a"];
    [[NSApplication sharedApplication] setMainMenu:bar];
    window=[[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,858,584)
        styleMask:7 backing:2 defer:NO];
    [window setTitle:@"SZU Reconnect"];[window setReleasedWhenClosed:NO];[window setDelegate:self];
    [window setBackgroundColor:[NSColor windowBackgroundColor]];root=[window contentView];
    NSImageView *scene=[[NSImageView alloc] initWithFrame:box(0,0,389,584)];
    [scene setImageScaling:1];
    NSString *path=[[NSBundle mainBundle] pathForResource:@"campus-night" ofType:@"png"];
    if(path)[scene setImage:[[NSImage alloc] initWithContentsOfFile:path]];
    [root addSubview:scene];
    [self label:@"✦  SZU Reconnect" x:31 y:30 width:325 height:32 size:20 color:0xffffff bold:YES];
    [self label:@"校园网自动重连" x:31 y:91 width:330 height:44 size:29 color:0xffffff bold:YES];
    [self label:@"开机自动检查，掉线后重新认证。" x:32 y:141 width:332 height:27 size:15 color:0xe2eaff bold:NO];
    [self label:@"连接设置" x:419 y:26 width:152 height:38 size:25 color:0x182342 bold:YES];
    status=[self label:@"" x:576 y:32 width:242 height:25 size:14 color:0x3456cf bold:YES];
    [status setAlignment:2];[status setAccessibilityLabel:@"后台校园网认证状态"];
    [self label:@"深圳大学   /   教学办公区有线网络   ·   net.szu.edu.cn" x:419 y:65 width:410 height:24 size:14 color:0x596984 bold:NO];
    [self label:@"网络接口" x:419 y:100 width:220 height:22 size:14 color:0x182342 bold:YES];
    cards=[[NSPopUpButton alloc] initWithFrame:box(416,124,338,37) pullsDown:NO];
    [cards setAccessibilityLabel:@"校园网以太网接口"];[cards setControlSize:3];[cards setFont:[NSFont systemFontOfSize:14]];[root addSubview:cards];
    refresh=[self button:@"刷新" action:@selector(refresh:) frame:box(753,124,68,36)];
    account=[self field:@"校园网账号" prompt:@"请输入校园网账号" y:178 secure:NO];
    pass=(NSSecureTextField *)[self field:@"校园网密码" prompt:@"请输入校园网密码" y:256 secure:YES];
    again=(NSSecureTextField *)[self field:@"确认密码" prompt:@"请再次输入密码" y:334 secure:YES];
    hint=[self label:@"" x:419 y:409 width:416 height:42 size:13 color:0x596984 bold:NO];
    [hint setLineBreakMode:0];[hint setMaximumNumberOfLines:2];
    detect=[self button:@"立即检测" action:@selector(inspect:) frame:box(415,455,143,46)];
    [detect setControlSize:3];[detect setToolTip:@"只读检测校园认证和两个外网站点，无需账号密码。快捷键 ⌘D"];
    save=[self button:@"保存并启用" action:@selector(save:) frame:box(564,455,257,46)];
    [save setControlSize:3];[save setBezelColor:rgb(0x3458df)];[save setKeyEquivalent:@"\r"];
    [save setFont:[NSFont boldSystemFontOfSize:16]];
    foot=[self label:@"" x:419 y:524 width:255 height:26 size:13 color:0x65748e bold:NO];
    remove=[self button:@"卸载并删除凭据" action:@selector(remove:) frame:box(672,514,154,36)];
    [refresh setToolTip:@"重新获取本机网络接口。快捷键 ⌘R"];
    [self refresh:nil];[self update:nil];
    [NSTimer scheduledTimerWithTimeInterval:2 target:self selector:@selector(update:) userInfo:nil repeats:YES];
    [window center];[window makeKeyAndOrderFront:nil];
    [[NSApplication sharedApplication] activateIgnoringOtherApps:YES];
}
-(BOOL)applicationShouldTerminateAfterLastWindowClosed:(NSApplication *)sender{return YES;}
-(BOOL)windowShouldClose:(id)sender{return !busy;}
-(NSApplicationTerminateReply)applicationShouldTerminate:(NSApplication *)sender{
    return busy?NSTerminateCancel:NSTerminateNow;
}
-(void)message:(NSString *)s error:(BOOL)error{
    [hint setStringValue:s];[hint setTextColor:error?[NSColor systemRedColor]:[NSColor secondaryLabelColor]];
}
-(void)update:(id)sender{
    BOOL installed=access(PLIST,F_OK)==0;
    [remove setHidden:!installed];
    NSDictionary *d=installed?state():nil;
    if(!validState(d)){
        [status setStringValue:installed?@"无法读取检查状态":@"未启用"];[status setTextColor:[NSColor secondaryLabelColor]];
        [foot setStringValue:@"macOS  1.2.0   ·   非官方工具"];return;
    }
    long long code=VAL(d,@"code");time_t t=(time_t)VAL(d,@"time");BOOL stale=time(NULL)-t>180||t-time(NULL)>60;
    BOOL paused=VAL(d,@"attempts")>=3 && code!=20;
    NSString *label=stale?(t>time(NULL)?@"请核对系统时间":@"检查状态已过期"):
        paused&&code!=48?descriptionFor(23):descriptionFor(code);
    [status setStringValue:label];
    [status setTextColor:!stale&&(code==0||code==1)?[NSColor systemGreenColor]:
        paused||code==24?[NSColor systemRedColor]:[NSColor systemOrangeColor]];
    struct tm local;char date[48]="";
    if(localtime_r(&t,&local))strftime(date,sizeof date,"%m-%d %H:%M:%S",&local);
    [foot setStringValue:F(@"上次检查  %s",date)];
}
-(void)refresh:(id)sender{
    if(busy)return;
    long idx=[cards indexOfSelectedItem];
    NSString *prior=idx>=0&&(unsigned long)idx<[available count]?textval([available objectAtIndex:idx],@"nic"):nil;
    available=interfaces();[cards removeAllItems];[detect setEnabled:[available count]>0];
    long selected=-1;
    for(unsigned long i=0;i<[available count];i++){
        NSDictionary *d=[available objectAtIndex:i];
        if(EQ(textval(d,@"nic"),prior))selected=(long)i;
        [cards addItemWithTitle:F(@"%@    ·    %@",GET(d,@"nic"),GET(d,@"ip"))];
    }
    if([available count]){
        if(!prior&&[available count]==1)selected=0;
        [cards selectItemAtIndex:selected];
        [save setEnabled:YES];
        [self message:prior&&selected<0?@"之前的网卡已断开。请重新选择校园网对应的以太网接口。":
            @"请核对以太网接口，列表可能包含 Wi-Fi。可先检测，无需输入密码。凭据仅保存在系统钥匙串。" error:prior&&selected<0];
    }else{
        [save setEnabled:NO];[cards addItemWithTitle:@"没有可用的网卡"];
        [self message:@"请接好校园网网线，等待网卡获取地址后点击“刷新”。" error:YES];
    }
}
-(void)setBusy:(BOOL)flag{
    busy=flag;[save setEnabled:!flag&&[available count]>0];[refresh setEnabled:!flag];
    [detect setEnabled:!flag&&[available count]>0];
    [remove setEnabled:!flag];[cards setEnabled:!flag];[account setEnabled:!flag];[pass setEnabled:!flag];[again setEnabled:!flag];
    [save setTitle:flag?@"正在配置…":@"保存并启用"];
    [detect setTitle:@"立即检测"];
}
-(void)clear{
    [pass setStringValue:@""];[again setStringValue:@""];[account setStringValue:@""];
}
-(BOOL)choose{
    long i=[cards indexOfSelectedItem];
    if(i<0||(unsigned long)i>=[available count]){
        [self message:@"请选择校园网对应的以太网接口。" error:YES];return NO;
    }
    pendingNIC=textval([available objectAtIndex:i],@"nic");
    pendingIP=textval([available objectAtIndex:i],@"ip");
    if(!EQ(address(pendingNIC),pendingIP)){
        [self message:@"网卡地址已变动或存在多个 IPv4 地址，请核对后刷新。" error:YES];return NO;
    }
    return YES;
}
-(void)inspect:(id)sender{
    if(busy||![available count]||![self choose])return;
    [self setBusy:YES];[save setTitle:@"保存并启用"];[detect setTitle:@"检测中…"];
    [self message:@"只读检查校园认证和两个外网站点，不使用登录信息。" error:NO];
    NSDictionary *selection=@{@"nic":pendingNIC,@"ip":pendingIP};
    [NSThread detachNewThreadSelector:@selector(inspectWorker:) toTarget:self withObject:selection];
}
-(void)inspectWorker:(NSDictionary *)selection{
    @autoreleasepool{
        NSDictionary *result=diagnoseNIC(textval(selection,@"nic"),textval(selection,@"ip"));
        [self performSelectorOnMainThread:@selector(showInspection:) withObject:result waitUntilDone:NO];
    }
}
-(void)showInspection:(NSDictionary *)result{
    NSString *title=textval(result,@"title");
    [self message:F(@"%@。本次只读检测未保存登录信息。",title) error:NO];
    NSAlert *dialog=[NSAlert new];[dialog setMessageText:title];
    [dialog setInformativeText:textval(result,@"detail")];[dialog addButtonWithTitle:@"完成"];
    [dialog runModal];[self setBusy:NO];
}
-(void)save:(id)sender{
    if(busy||![available count])return;
    NSString *u=[[account stringValue] stringByTrimmingCharactersInSet:[NSCharacterSet whitespaceAndNewlineCharacterSet]];
    NSString *pw=[pass stringValue];
    if(!boundedText(u)||!boundedText(pw)){
        [self message:@"请检查账号和密码是否为空或过长。" error:YES];return;
    }
    if(!EQ(pw,[again stringValue])){[self message:@"两次密码不一致，请重新确认。" error:YES];return;}
    if(![self choose])return;
    [account setStringValue:u];
    [self setBusy:YES];[self message:@"正在通过所选接口检查深大认证页…" error:NO];
    [NSThread detachNewThreadSelector:@selector(check:) toTarget:self withObject:pendingNIC];
}
-(void)check:(NSString *)nic{
    @autoreleasepool{
        int n=checkNIC(nic);
        [self performSelectorOnMainThread:@selector(checked:) withObject:NUM(n) waitUntilDone:NO];
    }
}
-(void)checked:(NSNumber *)result{
    int n=(int)[result longLongValue];
    if((n!=0&&n!=11)||!EQ(address(pendingNIC),pendingIP)){
        [self setBusy:NO];[self message:@"未能核实深大认证页，请检查网络和网卡。没有保存凭据。" error:YES];return;
    }
    [self message:@"请在系统弹窗中授权安装开机检查任务。" error:NO];
    NSDictionary *d=@{@"user":[account stringValue],@"password":[pass stringValue],@"nic":pendingNIC,@"ip":pendingIP};
    BOOL ok=admin(NO,JSON(d));[self setBusy:NO];
    if(ok){[self clear];[self message:n==0?@"已启用。当前已在线，新密码需等到下次认证时验证。":@"后台任务已启用。可关闭窗口，稍后查看连接状态。" error:NO];}
    else [self message:@"未完成安装。请检查管理员授权和系统提示。" error:YES];
    [self update:nil];
}
-(void)remove:(id)sender{
    if(busy)return;
    NSAlert *a=[NSAlert new];[a setMessageText:@"停止自动重连并删除本机凭据？"];
    [a setInformativeText:@"将移除启动任务和本工具添加的系统钥匙串项目。当前网络不会被主动断开。"];
    [a addButtonWithTitle:@"取消"];[a addButtonWithTitle:@"卸载"];
    if([a runModal]!=1001)return;
    [self setBusy:YES];BOOL ok=admin(YES,nil);[self setBusy:NO];
    if(ok)[self clear];
    [self message:ok?@"已卸载后台任务并删除凭据。":@"未完成卸载，请检查系统提示。" error:!ok];[self update:nil];
}
@end
int main(int argc,char **argv){
    @autoreleasepool{
        signal(SIGPIPE,SIG_IGN);
        if(argc==2 && !strcmp(argv[1],"--self-test")){
            NSDictionary *d=decode(JSON((@{@"check":@"ok"})));
            if(!EQ(textval(d,@"check"),@"ok")||!interfaces()||![NSColor labelColor])return 1;
            NSString *path=[[NSBundle mainBundle] pathForResource:@"campus-night" ofType:@"png"];
            if(!path||![[NSImage alloc] initWithContentsOfFile:path])return 2;
            puts("SZU Reconnect: framework and resource checks passed.");return 0;
        }
        if(argc==3 && !strcmp(argv[1],"--probe"))return checkNIC(S(argv[2]));
        if(argc>1 && !strncmp(argv[1],"--",2))return 64;
        if(geteuid()==0)return 77;
        NSApplication *app=[NSApplication sharedApplication];
        __attribute__((objc_precise_lifetime)) Controller *delegate=[Controller new];
        [app setActivationPolicy:0];[app setDelegate:delegate];[app run];return 0;
    }
}
