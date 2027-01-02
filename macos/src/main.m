#import "common.h"
#ifndef BRIDGE
#import <CoreLocation/CoreLocation.h>
#endif
#include <signal.h>
#include "journal.h"

static NSColor *rgb(int col){
    return [NSColor colorWithSRGBRed:((col>>16)&255)/255.0 green:((col>>8)&255)/255.0
                                blue:(col&255)/255.0 alpha:1];
}
static NSRect box(double x,double y,double w,double h){return NSMakeRect(x,600-y-h,w,h);}
static NSString *descriptionFor(long long code){
    switch(code){
        case 0:return @"网络正常";
        case 1:return @"已自动重连";
        case 9:return @"准备首次检查";
        case 10:return @"等待所选网卡连接";
        case 12:return @"无法确认认证状态";
        case 13:return @"暂时无法核实认证服务";
        case 14:return @"请查看深大认证页面";
        case 15:return @"等待已绑定的 Wi-Fi";
        case 16:return @"当前网络不匹配";
        case 17:return @"认证出口已变化";
        case 20:return @"正在重连";
        case 21:case 22:return @"等待重试";
        case 23:return @"自动登录已暂停";
        case 24:return @"无法读取系统钥匙串";
        case 40:return @"外网连接超时";
        case 41:return @"外网解析异常";
        case 42:return @"外网响应异常";
        case 43:return @"部分站点可用";
        case 44:return @"需要手动确认";
        case 45:return @"认证服务暂不可用";
        case 48:return @"状态异常，已暂停登录";
        default:return @"等待检查";
    }
}
static NSString *probeLabel(long long code){
    switch(code){
        case 1:return @"可达";
        case -1:return @"异常";
        case -2:return @"超时";
        case -3:return @"DNS";
        default:return @"未测";
    }
}
static NSString *guardAdvice(long long reason){
    switch(reason){
        case 1:return @"外网探测路径与所选网卡不一致或无法确认。\n请检查 VPN 分流，本轮保留当前连接。";
        case 2:return @"剩余时间不足以安全重登。\n已保留当前连接，下一轮重新检查。";
        case 3:return @"无法用所选网卡解析认证地址。\n请核对网卡 DNS 和 VPN 设置。";
        case 4:return @"独立探测未确认超时，或网卡仍有流量。\n本轮不注销，避免中断现有连接。";
        case 5:return @"钥匙串不可用或账号不匹配。\n请核对保存的校园网账号。";
        case 6:return @"认证预检未通过。\n本轮不注销，明确掉线后仍可正常登录。";
        case 7:return @"网卡或会话发生变化。\n已清除旧观察记录，下一轮重新核对。";
        case 8:return @"本轮未发出注销请求。\n已撤销预留，下一轮重新检查。";
        default:return nil;
    }
}
static NSString *stamp(long long value){
    struct tm local;char out[32];
    time_t t=(time_t)value;
    if(value>0 && localtime_r(&t,&local) && strftime(out,sizeof out,"%m-%d  %H:%M:%S",&local))return S(out);
    return @"—";
}
// Leave navigation on the illustrated rail reachable through either pane.
@interface RightPane:NSView
@end
@implementation RightPane
-(NSView *)hitTest:(NSPoint)p{return p.x<400?nil:[super hitTest:p];}
@end
#ifdef BRIDGE
@interface Controller:NSObject
#else
@interface Controller:NSObject <NSApplicationDelegate,NSWindowDelegate>
#endif
{
    NSWindow *window;NSView *root;
    NSTextField *account,*hint,*status,*foot,*portal,*external,*healthy,*guardLabel,*advice,*indicator;
    NSSecureTextField *pass,*again;
    NSPopUpButton *cards;
    NSSegmentedControl *paths;
    NSTextField *protectNote,*linkBadge;
    CLLocationManager *permission;
    NSString *pendingBinding;
    NSButton *save,*refresh,*remove,*detect,*protect;
    NSArray *available;NSString *pendingNIC,*pendingIP;
    NSView *settingsPane,*activityPane;
    NSTextField *metrics[3];
    NSBox *bars[24];
    NSTextView *list;
    NSSearchField *query;
    NSButton *manage,*activityTab,*settingsTab;
    NSArray *lines;
    long long historyMinute;
    BOOL busy,preview;
}
@end

@implementation Controller
-(NSTextField *)label:(NSString *)s x:(int)x y:(int)y width:(int)w height:(int)h size:(double)size color:(int)color bold:(BOOL)bold{
    NSTextField *v=[NSTextField labelWithString:s];
    [v setFrame:box(x,y,w,h)];[v setFont:bold?[NSFont boldSystemFontOfSize:size]:[NSFont systemFontOfSize:size]];
    [v setTextColor:color==0x182342?[NSColor labelColor]:color==0x596984||color==0x65748e?[NSColor secondaryLabelColor]:rgb(color)];[v setLineBreakMode:4];[root addSubview:v];return v;
}
-(void)panel:(NSRect)frame fill:(NSColor *)fill line:(NSColor *)line radius:(double)radius{
    NSBox *v=[[NSBox alloc] initWithFrame:frame];
    [v setBoxType:NSBoxCustom];[v setTitlePosition:NSNoTitle];[v setBorderType:NSLineBorder];
    [v setFillColor:fill];[v setBorderColor:line];[v setBorderWidth:1];[v setCornerRadius:radius];
    [root addSubview:v];
}
-(void)symbol:(NSString *)symbol frame:(NSRect)frame color:(NSColor *)color{
    NSImageView *v=[[NSImageView alloc] initWithFrame:frame];
    [v setImage:[NSImage imageWithSystemSymbolName:symbol accessibilityDescription:nil]];
    [v setImageScaling:NSImageScaleProportionallyUpOrDown];[v setContentTintColor:color];
    [root addSubview:v];
}
-(NSTextField *)metric:(NSString *)name y:(int)y{
    [self label:name x:44 y:y width:84 height:22 size:13 color:0xbdceed bold:NO];
    NSTextField *v=[self label:@"—" x:130 y:y width:226 height:22 size:13 color:0xf5f8ff bold:YES];
    [v setAlignment:NSTextAlignmentRight];[v setAccessibilityLabel:name];
    return v;
}
-(NSButton *)button:(NSString *)s action:(SEL)action frame:(NSRect)r{
    NSButton *v=[NSButton buttonWithTitle:s target:self action:action];
    [v setBezelStyle:1];[v setFrame:r];[root addSubview:v];return v;
}
-(NSTextField *)field:(NSString *)title prompt:(NSString *)placeholder y:(int)y secure:(BOOL)secure{
    [self label:title x:448 y:y+8 width:98 height:22 size:14 color:0x182342 bold:NO];
    NSRect r=box(540,y,311,34);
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
    [self buildWindow];
    NSDictionary *current=state();
    if(validState(current)&&protection(current).enabled)[protect setState:NSControlStateValueOn];
    if(validState(current)&&GET(current,@"link"))paths.selectedSegment=(long)VAL(current,@"link");
    else{
        BOOL wired=NO,wireless=NO;
        for(NSDictionary *item in interfaces()){
            int k=networkKind(textval(item,@"nic"));wired|=k==0;wireless|=k==1;
        }
        if(wireless&&!wired)paths.selectedSegment=1;
    }
    [self refresh:nil];[self update:nil];
    [NSTimer scheduledTimerWithTimeInterval:1 target:self selector:@selector(update:) userInfo:nil repeats:YES];
    [self overview:access(PLIST,F_OK)?settingsTab:activityTab];
    [window center];[window makeKeyAndOrderFront:nil];
    [[NSApplication sharedApplication] activateIgnoringOtherApps:YES];
}
-(void)buildWindow{
    window=[[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,900,600)
        styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable|NSWindowStyleMaskMiniaturizable backing:NSBackingStoreBuffered defer:NO];
    [window setTitle:@"SZU Reconnect"];[window setReleasedWhenClosed:NO];[window setDelegate:self];
    [window setBackgroundColor:[NSColor windowBackgroundColor]];root=[window contentView];
    // The window backdrop is not part of a cached content-view image.
    // Draw a real, appearance-aware surface underneath controls and labels.
    NSColor *surface=[NSColor windowBackgroundColor];
    [self panel:box(399,0,501,600) fill:surface line:surface radius:0];
    NSImageView *scene=[[NSImageView alloc] initWithFrame:box(0,0,400,600)];
    [scene setImageScaling:1];
    NSString *path=[[NSBundle mainBundle] pathForResource:@"campus-night" ofType:@"png"];
    if(path)[scene setImage:[[NSImage alloc] initWithContentsOfFile:path]];
    [root addSubview:scene];
    // The illustration always has a dark sky. Controls on the right use
    // semantic colors so they remain legible in both system appearances.
    [self symbol:@"wave.3.right.circle.fill" frame:box(29,29,25,25) color:rgb(0x9de6ff)];
    [self label:@"SZU Reconnect" x:62 y:30 width:213 height:27 size:18 color:0xffffff bold:YES];
    [self label:@"v1.7.0" x:320 y:34 width:62 height:18 size:13 color:0xc2d5ff bold:YES];
    [self label:@"校园网自动重连" x:28 y:79 width:345 height:47 size:32 color:0xffffff bold:YES];
    [self label:@"深圳大学   ·   校园网认证" x:30 y:132 width:345 height:24 size:15 color:0xd6e4ff bold:NO];

    [self panel:box(29,167,246,32) fill:[rgb(0x122e65) colorWithAlphaComponent:0.87]
            line:[rgb(0xdaeeff) colorWithAlphaComponent:0.33] radius:16];
    [self symbol:@"shield.checkered" frame:box(42,174,17,17) color:rgb(0x99f4dd)];
    linkBadge=[self label:@"等待设置接入方式" x:67 y:173 width:204 height:21 size:13 color:0xe7f6ff bold:YES];
    [self panel:box(22,296,356,282) fill:[rgb(0x0c1737) colorWithAlphaComponent:0.91]
            line:[rgb(0xccddff) colorWithAlphaComponent:0.29] radius:19];
    [self label:@"后台状态" x:44 y:315 width:83 height:23 size:13 color:0xc4d6fb bold:YES];
    foot=[self label:@"" x:129 y:315 width:227 height:23 size:13 color:0xc4d6fb bold:NO];
    [foot setAlignment:NSTextAlignmentRight];
    indicator=[self label:@"●" x:43 y:348 width:22 height:26 size:18 color:0x9de6ff bold:YES];
    status=[self label:@"" x:67 y:343 width:295 height:34 size:21 color:0xffffff bold:YES];
    [status setAccessibilityLabel:@"后台最新状态"];
    portal=[self metric:@"校园认证" y:390];
    external=[self metric:@"外网探测" y:419];
    healthy=[self metric:@"最近正常" y:448];
    guardLabel=[self metric:@"保护性重登" y:477];
    [self panel:box(44,508,312,1) fill:rgb(0x37466c) line:rgb(0x37466c) radius:0];
    advice=[self label:@"" x:44 y:523 width:312 height:43 size:13 color:0xd0e0ff bold:NO];
    [advice setLineBreakMode:NSLineBreakByWordWrapping];[advice setMaximumNumberOfLines:2];

    activityTab=[self button:@"连接概览" action:@selector(overview:) frame:box(23,218,176,49)];
    settingsTab=[self button:@"连接设置" action:@selector(overview:) frame:box(199,218,176,49)];
    for(NSButton *tab in @[activityTab,settingsTab]){
        tab.controlSize=NSControlSizeLarge;[tab setButtonType:NSButtonTypePushOnPushOff];
        tab.bezelColor=rgb(0x3056c9);
    }
    NSView *outer=root;
    settingsPane=[[RightPane alloc] initWithFrame:outer.bounds];
    [outer addSubview:settingsPane];root=settingsPane;
    [self label:@"连接设置" x:430 y:25 width:235 height:38 size:26 color:0x182342 bold:YES];
    [self label:@"net.szu.edu.cn   ·   非官方工具" x:432 y:66 width:414 height:22 size:13 color:0x596984 bold:NO];
    detect=[self button:@"立即检测" action:@selector(inspect:) frame:box(746,27,128,46)];
    [detect setControlSize:NSControlSizeLarge];
    [detect setToolTip:@"只读检测校园认证和两个外网站点，无需账号密码。快捷键 ⌘D"];

    NSColor *accent=[NSColor controlAccentColor];
    paths=[NSSegmentedControl segmentedControlWithLabels:@[@"有线直连",@"Wi-Fi 直连",@"共享路由器"]
           trackingMode:NSSegmentSwitchTrackingSelectOne target:self action:@selector(changeMode:)];
    paths.frame=box(429,93,442,35);
    [paths setControlSize:NSControlSizeLarge];paths.selectedSegment=0;
    [paths setAccessibilityLabel:@"接入方式"];[root addSubview:paths];
    cards=[[NSPopUpButton alloc] initWithFrame:box(427,132,353,43) pullsDown:NO];
    [cards setAccessibilityLabel:@"校园网接口"];[cards setControlSize:NSControlSizeLarge];
    [cards setFont:[NSFont systemFontOfSize:14]];[root addSubview:cards];
    refresh=[self button:@"刷新" action:@selector(refresh:) frame:box(782,132,91,43)];
    [refresh setControlSize:NSControlSizeLarge];[refresh setToolTip:@"重新获取本机网络接口。快捷键 ⌘R"];
    [self symbol:@"lock.shield" frame:box(432,194,18,18) color:accent];
    [self label:@"认证信息" x:458 y:193 width:125 height:23 size:15 color:0x182342 bold:YES];
    NSTextField *note=[self label:@"仅保存至本机系统钥匙串" x:599 y:196 width:268 height:23 size:13 color:0x596984 bold:NO];
    [note setAlignment:NSTextAlignmentRight];
    [self panel:box(430,226,440,172) fill:[NSColor controlBackgroundColor] line:[NSColor separatorColor] radius:14];
    account=[self field:@"校园网账号" prompt:@"输入校园网账号" y:243 secure:NO];
    pass=(NSSecureTextField *)[self field:@"校园网密码" prompt:@"输入校园网密码" y:295 secure:YES];
    again=(NSSecureTextField *)[self field:@"确认密码" prompt:@"再次输入密码" y:347 secure:YES];
    protect=[NSButton checkboxWithTitle:@"保护性重登" target:self action:@selector(toggled:)];
    [protect setFrame:box(431,407,130,25)];
    [protect setToolTip:@"保存后生效。仅在验证过凭据且持续超时、通过多项复核后，才会尝试注销本机再登录。"];
    [root addSubview:protect];
    protectNote=[self label:@"每次故障最多注销一次，可能中断远程连接" x:570 y:411 width:300 height:22 size:13 color:0x596984 bold:NO];
    hint=[self label:@"" x:432 y:438 width:435 height:42 size:13 color:0x596984 bold:NO];
    [hint setLineBreakMode:NSLineBreakByWordWrapping];[hint setMaximumNumberOfLines:2];
    save=[self button:@"保存并启用" action:@selector(save:) frame:box(426,485,448,49)];
    [save setControlSize:NSControlSizeLarge];[save setBezelColor:rgb(0x3458df)];[save setKeyEquivalent:@"\r"];
    [save setFont:[NSFont boldSystemFontOfSize:16]];
    [self symbol:@"clock.arrow.circlepath" frame:box(432,553,17,17) color:[NSColor secondaryLabelColor]];
    [self label:@"启用后，关闭窗口仍会检查" x:456 y:552 width:239 height:22 size:13 color:0x65748e bold:NO];
    remove=[self button:@"卸载并删除凭据" action:@selector(remove:) frame:box(713,542,160,37)];
    root=outer;[self buildOverview];
    [self overview:settingsTab];
    [window setInitialFirstResponder:cards];
}
-(BOOL)applicationShouldTerminateAfterLastWindowClosed:(NSApplication *)sender{return YES;}
-(BOOL)windowShouldClose:(id)sender{return !busy;}
-(NSApplicationTerminateReply)applicationShouldTerminate:(NSApplication *)sender{
    return busy?NSTerminateCancel:NSTerminateNow;
}
-(void)message:(NSString *)s error:(BOOL)error{
    [hint setStringValue:s];[hint setTextColor:error?[NSColor systemRedColor]:[NSColor secondaryLabelColor]];
}
-(void)renderRecord:(NSDictionary *)d installed:(BOOL)installed remnants:(BOOL)remnants now:(long long)now{
    [remove setHidden:!remnants];
    linkBadge.stringValue=!installed?@"本机保存  ·  每分钟检查":
        !validState(d)||!GET(d,@"link")?@"等待核实接入方式":
        VAL(d,@"link")==2?@"共享路由  ·  禁止主动注销":
        VAL(d,@"link")==1?@"Wi-Fi 直连  ·  已绑定网络":@"有线直连  ·  已绑定接口";
    [remove setTitle:installed?@"卸载并删除凭据":@"清理残留配置"];
    [foot setStringValue:@""];[guardLabel setStringValue:@"—"];
    [portal setStringValue:@"—"];[external setStringValue:@"—"];[healthy setStringValue:@"—"];
    [indicator setTextColor:rgb(0xffce79)];
    if(!installed){
        [status setStringValue:remnants?@"检测到残留配置":@"尚未启用"];
        [advice setStringValue:remnants?@"可清理残留的后台文件与钥匙串项目。":
            @"先选择网卡并点击“立即检测”。确认网络后，可保存凭据启用开机检查。"];
        if(!remnants)[indicator setTextColor:rgb(0xb6ccff)];
        return;
    }
    if(!validState(d)){
        [status setStringValue:@"无法读取检查状态"];
        [advice setStringValue:@"请稍等一轮检查。若仍无记录，请检查后台项目权限和安装目录。"];return;
    }
    long long time=VAL(d,@"time"),code=VAL(d,@"code");
    BOOL current=integerField(d,@"version")&&VAL(d,@"version")==170;
    NSString *source=!current?@"旧后台":code==9?@"等待首检":@"v1.7.0";
    [foot setStringValue:F(@"%@  %@",source,stamp(time))];
    if(now-time>180||time-now>60||VAL(d,@"last")-now>60){
        BOOL future=time>now||VAL(d,@"last")-now>60;
        [status setStringValue:future?@"系统时间异常":@"检查记录已过期"];
        [advice setStringValue:future?@"记录时间晚于当前时间，请核对系统时钟。":
            @"已超过 3 分钟未更新。唤醒后请稍等，再检查系统后台项目权限。"];return;
    }
    BOOL legacy=GET(d,@"stage")==nil;
    long long tries=VAL(d,@"attempts"),hold=holdReason(d);
    long long wait=VAL(d,@"retryAt")-now;
    long long a=VAL(d,@"a"),b=VAL(d,@"b");
    BOOL online=code==0||code==1||(code>=40&&code<=43);
    NSString *title=descriptionFor(code);
    NSString *tip=@"先点击“立即检测”，确认网卡、认证页面和外网站点的响应。";
    [portal setStringValue:online?@"在线":code==10?@"网卡未连接":code==9?@"等待检查":code==20?@"正在提交":@"未确认"];
    if(a||b)[external setStringValue:F(@"华为 %@   ·   Apple %@",probeLabel(a),probeLabel(b))];
    [healthy setStringValue:stamp(VAL(d,@"healthy"))];
    switch(code){
        case 0:case 1:
            [indicator setTextColor:rgb(0x67efc5)];
            tip=@"后台会继续检查。若远程连接仍有问题，请核对远程软件和 VPN。";break;
        case 9:tip=@"正在等待后台首次检查。保存成功后，账号和密码输入框会清空。";break;
        case 10:tip=@"请检查网线、转接器和 IPv4 地址。换网卡后需重新保存。";break;
        case 15:tip=@"请检查 Wi-Fi 自动加入与定位权限。\n后台无法确认网络时会暂停认证。";break;
        case 16:tip=@"已保留原绑定。切回原网络后自动检查，切换网络请重新保存。";break;
        case 17:tip=@"请核对路由器和校园网出口。确认网络可信后，再次选择并保存。";break;
        case 20:tip=@"正在等待认证响应，请勿重复提交。";break;
        case 24:tip=@"请检查系统钥匙串权限。更换版本后，可能需要原版本移除旧配置。";break;
        case 13:case 14:tip=@"下一轮将复查校园认证服务。\n请核对网卡 DNS 与 VPN 设置。";break;
        case 40:case 42:tip=@"校园认证仍在线。请核对 VPN、代理或校园网出口，程序不会主动注销。";break;
        case 41:tip=@"请检查 DNS 设置、VPN 和校园网出口。程序不会主动注销。";break;
        case 43:tip=@"至少一个外网站点可达。建议稍后再次检测，无需重复登录。";break;
    }
    Protection g=protection(d);
    NSString *mode=!GET(d,@"guard")?@"旧版后台":!g.enabled?@"未开启":g.held?@"等待稳定恢复":
        !g.proof?@"等待自动登录验证":!g.baseline||now-g.baseline>=86400?@"等待双站正常":
        g.count?@"正在复核超时":@"已开启";
    [guardLabel setStringValue:VAL(d,@"link")==2?@"关闭 · 保护其他设备":mode];
    [guardLabel setToolTip:g.proof?F(@"最近验证    %@",stamp(g.proof)):@"需后台成功登录后才能验证凭据。"];
    if(g.enabled&&code==40){
        NSString *reason=integerField(d,@"guardReason")?guardAdvice(VAL(d,@"guardReason")):nil;
        tip=g.held?@"本次故障不会重复注销。认证和双站连续正常满 3 分钟后解除限制。":
            !g.proof?@"需先由后台成功登录验证凭据。请检查 VPN 与校园网出口。":
            reason?reason:!g.baseline||now-g.baseline>=86400?
            @"本轮不注销，等待本次连接双站均正常。\n明确掉线后仍会自动登录。":
            g.count?F(@"双站超时已观察 %lld 秒，至少需 180 秒。\n下一轮复查认证与外网路径。",time-g.start):
            @"尚未满足重登条件。请检查网卡、VPN、网络流量与校园网出口。";
    }
    if(legacy){
        if(online)title=@"校园网已认证";
        [indicator setTextColor:rgb(0xb6ccff)];
        tip=@"旧版后台未检测外网。请在连接概览更新后台。";
    }
    if(hold&&code!=20){
        [indicator setTextColor:rgb(0xff999c)];
        title=descriptionFor(hold);
        tip=hold==44?@"请到认证页处理账号限制或验证提示。待认证和外网恢复后继续检查。":
            @"请先到认证页手动登录，等待后台确认恢复。若密码有误，请重新保存。";
    }else if(!legacy&&code!=20&&wait>0){
        NSString *why=VAL(d,@"stage")?@"临时故障":F(@"未确认 %lld / 3 次",tries);
        tip=F(@"%@   ·   最早 %02lld:%02lld 后可重试\n后台仍会检查网络，恢复后自动更新。",why,wait/60,wait%60);
    }else if(code==21||code==22||code==45){
        tip=@"后台将再次核对校园网状态。请保持网络连接，无需重新输入密码。";
    }
    if(code==1&&(a!=1||b!=1)){
        [indicator setTextColor:rgb(0xffce79)];
        title=@"已重连，单站异常";tip=@"校园网已恢复，仍有一个站点未通过。\n下一轮继续复查。";
    }
    [status setStringValue:title];[advice setStringValue:tip];
}
-(void)update:(id)sender{
    if(preview)return;
    long long minute=time(NULL)/60;
    if(!activityPane.hidden&&historyMinute!=minute&&!query.stringValue.length){
        historyMinute=minute;[self reloadHistory:nil];
    }
    BOOL installed=access(PLIST,F_OK)==0;
    BOOL remnants=installed||access(BASE,F_OK)==0;
    [self renderRecord:installed?state():nil installed:installed remnants:remnants now:time(NULL)];
}
-(BOOL)writePreview:(NSString *)path settings:(BOOL)settings{
    // Offline CI snapshot. Do not launch a run loop, load a status file,
    // enumerate interfaces, attach timers, inspect network or install a job.
    preview=YES;
    [self buildWindow];[window setAppearance:[NSAppearance appearanceNamed:NSAppearanceNameAqua]];
    [cards addItemWithTitle:@"en5    ·    192.0.2.16"];
    [self message:@"此处展示模拟数据。可先检测所选网卡，无需输入账号密码。" error:NO];
    long long now=time(NULL);
    NSDictionary *sample=record(now,1,0,0,0,0,now,1,1);
    if(!validState(sample))return NO;
    // Exercise transitions on the same controls to catch old metrics
    // remaining visible during an outage, a stale check or a partial uninstall.
    [self renderRecord:sample installed:YES remnants:YES now:now];
    if(!EQ([status stringValue],@"已自动重连"))return NO;
    [self renderRecord:sample installed:YES remnants:YES now:now+181];
    if(!EQ([status stringValue],@"检查记录已过期")||!EQ([external stringValue],@"—"))return NO;
    NSDictionary *timeout=record(now,40,0,0,0,0,now-60,-2,-2);
    [self renderRecord:timeout installed:YES remnants:YES now:now];
    if(!EQ([portal stringValue],@"在线")||!EQ([status stringValue],@"外网连接超时"))return NO;
    NSMutableDictionary *route=[withGuard(timeout,(Protection){.enabled=1,.proof=now-300,.baseline=now-300}) mutableCopy];
    route[@"guardReason"]=@1;
    [self renderRecord:route installed:YES remnants:YES now:now];
    if(![advice.stringValue containsString:@"VPN"])return NO;
    [self renderRecord:record(now,1,0,0,0,0,now,1,-2) installed:YES remnants:YES now:now];
    if(![status.stringValue containsString:@"单站异常"])return NO;
    Protection demo={.enabled=1,.held=now-30,.proof=now-3600,.baseline=now-300};
    [self renderRecord:withGuard(timeout,demo) installed:YES remnants:YES now:now];
    if(!EQ([guardLabel stringValue],@"等待稳定恢复"))return NO;
    [protect setState:NSControlStateValueOn];
    NSMutableDictionary *display=[withGuard(sample,demo) mutableCopy];
    display[@"version"]=NUM(170);display[@"link"]=@0;
    sample=display;
    NSDictionary *cooldown=record(now,45,0,now,1,0,0,0,0);
    [self renderRecord:cooldown installed:YES remnants:YES now:now+15];
    if(![[advice stringValue] containsString:@"04:45"])return NO;
    [self renderRecord:nil installed:NO remnants:YES now:now];
    if(!EQ([status stringValue],@"检测到残留配置"))return NO;
    [self renderRecord:sample installed:YES remnants:YES now:now];
    [self overview:activityTab];
    if(lines.count!=1440||![list.string containsString:@"保护性重登"])return NO;
    query.stringValue=@"#40";[self filterRows:nil];
    if(![list.string containsString:@"超时"]||[list.string containsString:@"#0 "])return NO;
    query.stringValue=@"";[self filterRows:nil];
    if(![foot.stringValue containsString:@"v1.7.0"])return NO;
    if(settings){
        [self overview:settingsTab];
        paths.selectedSegment=2;
        [protect setState:NSControlStateValueOff];[protect setEnabled:NO];
        protectNote.stringValue=@"共享网络只在明确掉线后登录，不主动注销";
        [cards removeAllItems];[cards addItemWithTitle:@"Wi-Fi   ·   en0   ·   192.0.2.16"];
        [self message:@"限获准网络，只在一台常开电脑启用。网关或校园出口变化后请重新保存。" error:NO];
        NSMutableDictionary *shared=[withGuard(sample,(Protection){0}) mutableCopy];
        shared[@"link"]=@2;
        [self renderRecord:shared installed:YES remnants:YES now:now];
        if(![linkBadge.stringValue containsString:@"共享路由"])return NO;
    }
    [window displayIfNeeded];[root layoutSubtreeIfNeeded];
    NSRect area=[root bounds];
    NSBitmapImageRep *rep=[root bitmapImageRepForCachingDisplayInRect:area];
    if(!rep)return NO;
    [root cacheDisplayInRect:area toBitmapImageRep:rep];
    NSData *png=[rep representationUsingType:NSBitmapImageFileTypePNG properties:@{}];
    return [png writeToFile:path atomically:YES];
}
-(void)changeMode:(id)sender{
    if(preview||busy)return;
    [cards removeAllItems];[self refresh:sender];
}
-(void)refresh:(id)sender{
    if(busy||preview)return;
    long idx=[cards indexOfSelectedItem];
    NSString *prior=idx>=0&&(unsigned long)idx<[available count]?textval([available objectAtIndex:idx],@"nic"):nil;
    int mode=(int)paths.selectedSegment;
    NSMutableArray *allowed=[NSMutableArray array];
    for(NSDictionary *entry in interfaces()){
        NSString *nic=textval(entry,@"nic");int kind=networkKind(nic);
        if(kind<0||(mode!=2&&mode!=kind))continue;
        NSString *draft=selectLink(nic,mode);
        if(kind==1&&!draft&&sender&&mode==1){
            if(!permission)permission=[CLLocationManager new];
            if(permission.authorizationStatus==kCLAuthorizationStatusNotDetermined)
                [permission requestWhenInUseAuthorization];
        }
        [allowed addObject:@{@"nic":nic,@"ip":textval(entry,@"ip"),@"kind":NUM(kind),@"draft":draft?:@""}];
    }
    [protect setEnabled:mode!=2];if(mode==2)[protect setState:NSControlStateValueOff];
    protectNote.stringValue=mode==2?@"共享网络只在明确掉线后登录，不主动注销":@"每次故障最多注销一次，可能中断远程连接";
    available=allowed;[cards removeAllItems];[detect setEnabled:[available count]>0];
    long selected=-1;
    for(unsigned long i=0;i<[available count];i++){
        NSDictionary *d=[available objectAtIndex:i];
        if(EQ(textval(d,@"nic"),prior))selected=(long)i;
        NSString *label=VAL(d,@"kind")?wirelessLabel(textval(d,@"draft")):@"以太网";
        [cards addItemWithTitle:F(@"%@   ·   %@   ·   %@",label,GET(d,@"nic"),GET(d,@"ip"))];
    }
    if([available count]){
        if(!prior&&[available count]==1)selected=0;
        if(selected<0){
            [cards addItemWithTitle:@"请选择网络接口…"];
            selected=(long)[available count];
        }
        [cards selectItemAtIndex:selected];
        [save setEnabled:YES];
        [self message:prior&&selected<0?@"原网络接口已断开，请核对后重新选择。":
            mode==2?@"限获准网络，只在一台常开电脑启用。网关或校园出口变化后请重新保存。":
            mode==1?@"仅绑定当前 Wi-Fi。请启用自动加入。若系统无法提供无线网络名称，后台将暂停登录。":
            @"网线直接接入校园网。立即检测仅检查网络，无需填写密码。" error:prior&&selected<0];
    }else{
        [save setEnabled:NO];[cards addItemWithTitle:@"没有可用的网卡"];
        [self message:mode==1?@"请先连接指定 Wi-Fi，获取 IPv4 地址后刷新。":@"请连接网络并等待取得 IPv4 地址，然后刷新。" error:YES];
    }
}
-(void)setBusy:(BOOL)flag{
    activityTab.enabled=settingsTab.enabled=!flag;
    [paths setEnabled:!flag];[protect setEnabled:!flag&&paths.selectedSegment!=2];busy=flag;[save setEnabled:!flag&&[available count]>0];[refresh setEnabled:!flag];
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
        [self message:@"请选择校园网对应的网络接口。" error:YES];return NO;
    }
    pendingNIC=textval([available objectAtIndex:i],@"nic");
    pendingIP=textval([available objectAtIndex:i],@"ip");
    pendingBinding=textval([available objectAtIndex:i],@"draft");
    if(!pendingBinding.length||!EQ(selectLink(pendingNIC,(int)paths.selectedSegment),pendingBinding)){
        if(VAL([available objectAtIndex:i],@"kind")==1&&!pendingBinding.length){
            if(!permission)permission=[CLLocationManager new];
            if(permission.authorizationStatus==kCLAuthorizationStatusNotDetermined)
                [permission requestWhenInUseAuthorization];
        }
        [self message:@"无法核实当前网络。请检查 Wi-Fi 定位权限、网关和网络连接，刷新后再试。" error:YES];return NO;
    }
    if(!EQ(address(pendingNIC),pendingIP)){
        [self message:@"网卡地址已变动或存在多个 IPv4 地址，请核对后刷新。" error:YES];return NO;
    }
    return YES;
}
-(void)inspect:(id)sender{
    if(busy||preview||![available count]||![self choose])return;
    [self setBusy:YES];[save setTitle:@"保存并启用"];[detect setTitle:@"检测中…"];
    [self message:@"只读检查校园认证和两个外网站点，不使用登录信息。" error:NO];
    NSDictionary *selection=@{@"binding":pendingBinding,@"ip":pendingIP};
    [NSThread detachNewThreadSelector:@selector(inspectWorker:) toTarget:self withObject:selection];
}
-(void)inspectWorker:(NSDictionary *)selection{
    @autoreleasepool{
        NSDictionary *result=inspectLink(textval(selection,@"binding"),textval(selection,@"ip"));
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
-(void)toggled:(id)sender{
    [self message:@"设置在保存后生效。要单独更改保护开关，请前往连接概览。" error:NO];
}
-(void)save:(id)sender{
    if(busy||preview||![available count]||![self choose])return;
    if(!access(PLIST,F_OK)){
        NSDictionary *existing=state();
        if(!validState(existing)||!integerField(existing,@"version")||VAL(existing,@"version")!=170){
            [self message:@"先到连接概览更新后台，等新版本完成检查后再修改配置。" error:YES];return;
        }
    }
    NSString *u=[[account stringValue] stringByTrimmingCharactersInSet:[NSCharacterSet whitespaceAndNewlineCharacterSet]];
    NSString *pw=[pass stringValue];
    if(!boundedText(u)||!boundedText(pw)){
        [self message:@"请检查账号和密码是否为空或过长。" error:YES];return;
    }
    if(!EQ(pw,[again stringValue])){[self message:@"两次密码不一致，请重新确认。" error:YES];return;}
    if([protect state]==NSControlStateValueOn){
        NSAlert *dialog=[NSAlert new];
        [dialog setMessageText:@"启用保护性重登？"];
        [dialog setInformativeText:@"认证在线但双站持续超时至少 3 分钟，且通过多项复核后，后台可注销本机并重新登录。此操作可能中断远程连接、VPN 和下载。登录失败时可能需要现场恢复。"];
        [dialog addButtonWithTitle:@"取消"];[dialog addButtonWithTitle:@"确认启用"];
        if([dialog runModal]!=1001)return;
    }
    [account setStringValue:u];
    [self setBusy:YES];[self message:@"正在通过所选接口检查深大认证页…" error:NO];
    [NSThread detachNewThreadSelector:@selector(check:) toTarget:self withObject:pendingBinding];
}
-(void)check:(NSString *)binding{
    @autoreleasepool{
        NSDictionary *checked=checkLink(binding,pendingIP);
        [self performSelectorOnMainThread:@selector(checked:) withObject:checked waitUntilDone:NO];
    }
}
-(void)checked:(NSDictionary *)result{
    int n=(int)VAL(result,@"code");
    NSString *binding=textval(result,@"binding");
    if((n!=0&&n!=11)||!verifyLinkSelection(binding,pendingNIC,pendingIP)){
        [self setBusy:NO];[self message:n==17?@"出口不匹配。请核对接入方式与路由器网络。":@"未能核实深大认证页，请检查网络和网卡。没有保存凭据。" error:YES];return;
    }
    [self message:@"请在系统弹窗中授权安装开机检查任务。" error:NO];
    NSDictionary *d=@{@"user":[account stringValue],@"password":[pass stringValue],@"nic":pendingNIC,@"binding":binding,@"ip":pendingIP,@"protect":NUM([protect state]==NSControlStateValueOn)};
    BOOL ok=admin(NO,JSON(d));[self setBusy:NO];
    if(ok){[self clear];[self message:n==0?@"当前已在线，保存的密码要到下次认证时才能验证。请查看左侧后台状态。":@"后台任务已启用。可关闭窗口，稍后查看连接状态。" error:NO];}
    else [self message:@"未完成安装。请检查管理员授权和系统提示。" error:YES];
    [self update:nil];
}
-(void)remove:(id)sender{
    if(busy||preview)return;
    NSAlert *a=[NSAlert new];[a setMessageText:@"停止自动重连并删除本机凭据？"];
    [a setInformativeText:@"此操作对整台 Mac 生效。启动任务、检查记录和本工具的系统钥匙串项目将被删除。不会主动注销当前网络。"];
    [a addButtonWithTitle:@"取消"];[a addButtonWithTitle:@"卸载"];
    if([a runModal]!=1001)return;
    [self setBusy:YES];[save setTitle:@"正在移除…"];BOOL ok=admin(YES,nil);[self setBusy:NO];
    if(ok){[self clear];[protect setState:NSControlStateValueOff];}
    [self message:ok?@"已卸载后台任务并删除凭据。":@"未完成卸载，请检查系统提示。" error:!ok];[self update:nil];
}
#include "dashboard.inc"
@end
int main(int argc,char **argv){
    @autoreleasepool{
        signal(SIGPIPE,SIG_IGN);
        if(argc==2 && !strcmp(argv[1],"--self-test")){
            NSDictionary *d=decode(JSON((@{@"check":@"ok"})));
            if(!EQ(textval(d,@"check"),@"ok")||![NSColor labelColor])return 1;
            for(int c=40;c<=45;c++)if(EQ(descriptionFor(c),@"等待检查"))return 3;
            if(!EQ(probeLabel(-2),@"超时")||!EQ(probeLabel(1),@"可达"))return 4;
            NSString *path=[[NSBundle mainBundle] pathForResource:@"campus-night" ofType:@"png"];
            if(!path||![[NSImage alloc] initWithContentsOfFile:path])return 2;
            puts("SZU Reconnect: framework and resource checks passed.");return 0;
        }
        if(argc==3 && (!strcmp(argv[1],"--preview")||!strcmp(argv[1],"--preview-settings"))){
            if(geteuid()==0)return 77;
            [[NSApplication sharedApplication] setActivationPolicy:1];
            return [[Controller new] writePreview:S(argv[2]) settings:!strcmp(argv[1],"--preview-settings")]?0:1;
        }
        if(argc==3 && !strcmp(argv[1],"--probe"))return checkNIC(S(argv[2]));
        if(argc>1 && !strncmp(argv[1],"--",2))return 64;
        if(geteuid()==0)return 77;
        NSApplication *app=[NSApplication sharedApplication];
        __attribute__((objc_precise_lifetime)) Controller *delegate=[Controller new];
        [app setActivationPolicy:0];[app setDelegate:delegate];[app run];return 0;
    }
}
