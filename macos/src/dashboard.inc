// Included in Controller. Only a user action can export or inspect local apps.
-(void)overview:(id)sender{
    if(busy)return;
    BOOL show=sender!=settingsTab;
    [settingsPane setHidden:show];[activityPane setHidden:!show];
    [activityTab setState:show];[settingsTab setState:!show];
    [save setKeyEquivalent:show?@"":@"\r"];
    if(show){
        [window makeFirstResponder:query];
        [self reloadHistory:nil];
    }else [window makeFirstResponder:cards];
}
-(void)buildOverview{
    NSView *container=root;
    activityPane=[[RightPane alloc] initWithFrame:container.bounds];
    [container addSubview:activityPane];root=activityPane;
    [self label:@"连接概览" x:430 y:24 width:220 height:38 size:26 color:0x182342 bold:YES];
    [self label:@"今日概况   ·   本地时间" x:431 y:65 width:300 height:21 size:13 color:0x596984 bold:NO];
    NSButton *reload=[self button:@"刷新记录" action:@selector(reloadHistory:) frame:box(744,26,130,44)];
    reload.controlSize=NSControlSizeLarge;
    NSArray *names=@[@"异常时段",@"估计异常时长",@"自动重连"];
    for(int i=0;i<3;i++){
        int x=430+150*i;
        [self panel:box(x,99,140,83) fill:NSColor.controlBackgroundColor line:NSColor.separatorColor radius:14];
        [self label:names[i] x:x+14 y:111 width:118 height:19 size:13 color:0x596984 bold:NO];
        metrics[i]=[self label:@"—" x:x+14 y:135 width:119 height:39 size:22 color:0x182342 bold:YES];
        metrics[i].textColor=i==2?NSColor.systemGreenColor:NSColor.labelColor;
    }
    [self label:@"最近 24 小时" x:430 y:201 width:160 height:22 size:15 color:0x182342 bold:YES];
    [self label:@"绿 正常    橙 部分可用    红 异常    灰 无记录" x:576 y:204 width:301 height:20 size:12 color:0x596984 bold:NO];
    for(int i=0;i<24;i++){
        [self panel:box(431+i*18.4,232,15,22) fill:NSColor.separatorColor line:NSColor.clearColor radius:4];
        bars[i]=(NSBox *)root.subviews.lastObject;
    }
    [self label:@"23 小时前" x:431 y:261 width:120 height:18 size:12 color:0x596984 bold:NO];
    [self label:@"当前" x:840 y:261 width:42 height:18 size:12 color:0x596984 bold:NO];
    [self label:@"检查记录" x:430 y:298 width:110 height:24 size:15 color:0x182342 bold:YES];
    query=[[NSSearchField alloc] initWithFrame:box(554,290,316,32)];
    query.placeholderString=@"搜索时间、重登、超时或 #代码";
    query.target=self;query.action=@selector(filterRows:);
    query.sendsSearchStringImmediately=YES;
    [root addSubview:query];
    NSScrollView *scroll=[[NSScrollView alloc] initWithFrame:box(430,334,440,183)];
    scroll.hasVerticalScroller=YES;scroll.autohidesScrollers=YES;
    scroll.borderType=NSBezelBorder;
    list=[[NSTextView alloc] initWithFrame:NSMakeRect(0,0,scroll.contentSize.width,scroll.contentSize.height)];
    list.editable=NO;list.selectable=YES;list.verticallyResizable=YES;
    list.autoresizingMask=NSViewWidthSizable;list.textContainer.widthTracksTextView=YES;
    list.textContainerInset=NSMakeSize(7,8);
    list.font=[NSFont monospacedSystemFontOfSize:12 weight:NSFontWeightRegular];
    list.textColor=NSColor.labelColor;
    NSMutableParagraphStyle *style=[NSMutableParagraphStyle new];style.lineSpacing=6;
    list.defaultParagraphStyle=style;
    scroll.documentView=list;[root addSubview:scroll];
    [self button:@"远程自检" action:@selector(remoteCheck:) frame:box(425,537,126,41)];
    [self button:@"导出报告" action:@selector(exportReport:) frame:box(551,537,122,41)];
    manage=[self button:@"更新后台" action:@selector(manageWorker:) frame:box(678,537,198,41)];
    root=container;
}
-(void)filterRows:(id)sender{
    NSString *term=[query.stringValue stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    NSMutableArray *visible=[NSMutableArray array];
    for(NSString *line in lines){
        if(!term.length||[line localizedCaseInsensitiveContainsString:term])[visible addObject:line];
    }
    [list setTextColor:NSColor.labelColor];
    list.string=visible.count?[visible componentsJoinedByString:@"\n"]:
        term.length?@"没有符合条件的记录。":@"还没有检查记录。请先配置后台，再等待下一轮检查。";
    [list scrollRangeToVisible:NSMakeRange(0,0)];
}
-(void)reloadHistory:(id)sender{
    long long now=time(NULL);
    NSArray *rows;
    if(preview){
        NSMutableArray *demo=[NSMutableArray array];
        for(int i=1439;i>=0;i--){
            int c=i>=1&&i<7?40:i==0?1:i==180?43:0;
            [demo addObject:@[NUM(now-i*60),NUM(c),NUM(c==40?-2:1),NUM(c==40||c==43?-2:1),NUM(c==1?7:0),@0]];
        }
        rows=demo;
    }else rows=readChecks();
    NSDate *midnight=[NSCalendar.currentCalendar startOfDayForDate:NSDate.date];
    NSDictionary *d=summaryFor(rows,now,(long long)midnight.timeIntervalSince1970);
    metrics[0].stringValue=!rows.count?@"—":F(@"%lld 段",VAL(d,@"outages"));
    long long duration=VAL(d,@"duration");
    metrics[1].stringValue=!rows.count||(!duration&&VAL(d,@"outages"))?@"—":
        duration>0&&duration<60?@"< 1 分钟":F(@"%lld 分钟",duration/60);
    metrics[2].stringValue=!rows.count?@"—":F(@"%lld 次",VAL(d,@"logins"));
    NSArray *colors=@[NSColor.separatorColor,rgb(0x19ae92),NSColor.systemOrangeColor,NSColor.systemRedColor];
    NSArray *labels=@[@"无记录",@"正常",@"部分可用",@"异常"];
    for(int i=0;i<24;i++){
        int level=[d[@"hours"][i] intValue];
        bars[i].fillColor=colors[level];
        bars[i].toolTip=F(@"%@  %@",stamp((now/3600-23+i)*3600),labels[level]);
    }
    NSMutableArray *formatted=[NSMutableArray array];
    for(NSArray *r in [rows reverseObjectEnumerator]){
        int c=[r[Result] intValue],e=[r[Events] intValue];
        NSString *note=e&2?@"保护性重登":e&1?@"已预留重登":e&8?@"保护已恢复":
            e&16?@"复核未通过":e&4?@"已提交认证":@"";
        NSString *sites=[r[SiteA] intValue]?F(@"%@/%@",probeLabel([r[SiteA] intValue]),probeLabel([r[SiteB] intValue])):@"";
        [formatted addObject:F(@"%@  #%-2d  %@  %@  %@%@",stamp([r[Stamp] longLongValue]),c,
            descriptionFor(c),sites,note,[r[Locked] intValue]?@" 暂停":@"")];
    }
    if(!rows)[formatted addObject:@"历史暂时无法读取。原文件已保留，请检查磁盘状态。"];
    lines=formatted;[self filterRows:nil];
    NSDictionary *current=preview?nil:state();
    BOOL installed=preview||access(PLIST,F_OK)==0;
    BOOL future=integerField(current,@"version")&&VAL(current,@"version")>170;
    BOOL shared=validState(current)&&VAL(current,@"link")==2&&VAL(current,@"version")==170;
    manage.enabled=installed&&!future&&!shared;
    manage.title=shared?@"共享网络不注销":future?@"请用新版应用管理":!installed?@"后台未安装":!preview&&(!integerField(current,@"version")||VAL(current,@"version")!=170)?
        @"保留配置更新后台":preview||(validState(current)&&protection(current).enabled)?@"关闭保护性重登":@"开启保护性重登";
}
-(void)manageWorker:(id)sender{
    if(preview||busy||access(PLIST,F_OK))return;
    NSDictionary *current=state();
    if(!validState(current)){NSBeep();return;}
    BOOL upgrade=!integerField(current,@"version")||VAL(current,@"version")!=170;
    if(!upgrade&&VAL(current,@"link")==2)return;
    BOOL enable=!protection(current).enabled;
    NSAlert *dialog=[NSAlert new];
    dialog.messageText=upgrade?@"保留现有配置更新后台？":enable?@"启用保护性重登？":@"关闭保护性重登？";
    dialog.informativeText=upgrade?@"沿用钥匙串、网卡、重试限制和保护状态。授权后更新后台程序，若钥匙串不可用会尝试回滚。":
        enable?@"复核持续双站超时后会尝试注销本机，可能中断远程控制、下载和 VPN。失败时可能需要在现场恢复。":
        @"校园网明确掉线时仍会自动登录。";
    [dialog addButtonWithTitle:@"取消"];[dialog addButtonWithTitle:@"确认并授权"];
    if([dialog runModal]!=1001)return;
    [self setBusy:YES];
    BOOL ok=admin(NO,JSON((@{@"mode":upgrade?@"upgrade":@"toggle",@"protect":NUM(enable),
        @"expected":NUM(!enable)})));
    [self setBusy:NO];
    NSDictionary *result=state();
    if(ok&&validState(result))protect.state=paths.selectedSegment!=2&&protection(result).enabled;
    if(ok&&upgrade){
        NSAlert *note=[NSAlert new];
        note.messageText=@"已放入新版后台";
        note.informativeText=@"下一轮检查结束后，概览会显示 v1.7.0。确认运行前会保留旧版备份。";
        [note addButtonWithTitle:@"知道了"];[note runModal];
    }
    [self update:nil];[self reloadHistory:nil];
}
-(void)remoteCheck:(id)sender{
    if(busy||preview)return;
    BOOL uu=NO;
    for(NSRunningApplication *app in NSWorkspace.sharedWorkspace.runningApplications){
        NSString *name=app.localizedName.lowercaseString;
        if([name containsString:@"uu远程"]||[name containsString:@"uu 远程"]||[name containsString:@"uuremote"]||[name containsString:@"uu remote"])uu=YES;
    }
    NSString *sleep=@"未能读取，请检查系统设置";
    NSTask *task=[NSTask new];NSPipe *pipe=[NSPipe pipe];
    task.launchPath=@"/usr/bin/pmset";task.arguments=@[@"-g",@"live"];
    task.standardOutput=pipe;task.standardError=[NSFileHandle fileHandleWithNullDevice];
    if([task launchAndReturnError:NULL]){
        NSData *bytes=[pipe.fileHandleForReading readDataToEndOfFile];[task waitUntilExit];
        NSRegularExpression *re=[NSRegularExpression regularExpressionWithPattern:@"(?m)^\\s*sleep\\s+(\\d+)" options:0 error:NULL];
        NSString *text=STR(bytes)?:@"";
        NSTextCheckingResult *hit=[re firstMatchInString:text options:0 range:NSMakeRange(0,text.length)];
        if(hit){
            int mins=[[text substringWithRange:[hit rangeAtIndex:1]] intValue];
            sleep=mins?F(@"闲置 %d 分钟后可能睡眠",mins):@"未设置定时睡眠";
        }
    }
    NSAlert *a=[NSAlert new];a.messageText=@"远程自检";
    a.informativeText=F(@"UU 远程    %@\n电源策略    %@\n后台状态    %@\n\n仅根据应用名称和当前电源设置判断，无法确认远程服务可用。请用校外网络试连，注意合盖和文件保险箱的影响。",uu?@"检测到应用运行":@"未识别到应用",sleep,status.stringValue);
    [a runModal];
}
-(void)exportReport:(id)sender{
    if(preview||busy)return;
    NSSavePanel *panel=[NSSavePanel savePanel];panel.nameFieldStringValue=@"SZU-Reconnect-诊断.txt";
    panel.message=@"导出最近最多 2,880 条检查时间和结果。不含账号、密码、IP 或请求内容。";
    if([panel runModal]!=NSModalResponseOK)return;
    NSError *error=nil;
    NSString *body=F(@"SZU Reconnect 1.7.0 · macOS\n华为 / Apple   ·   本地时间，最新在前\n%@\n",
        [lines componentsJoinedByString:@"\n"]);
    if(![body writeToURL:panel.URL atomically:YES encoding:NSUTF8StringEncoding error:&error])[NSApp presentError:error];
}
