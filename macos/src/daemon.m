#import "common.h"
#include <signal.h>
int main(int argc,char **argv){
    @autoreleasepool{
        signal(SIGPIPE,SIG_IGN);
        if(argc==2 && !strcmp(argv[1],"--self-test")){
            return EQ(textval(decode(JSON((@{@"test":@"ok"}))),@"test"),@"ok")?0:1;
        }
        return control(argc,argv);
    }
}
