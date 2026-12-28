#ifdef NDEBUG
#undef NDEBUG
#endif
#import "../src/common.h"
#include <assert.h>
#ifdef NDEBUG
#error Offline scenario checks must be active
#endif

// Pure state fixtures. Do not read the live status, network or keychain.
int main(void){
    @autoreleasepool {
        assert(validState(decode(initialState())));
        assert(boundedText(@"用户@校园"));
        assert(!boundedText(@"") && !boundedText(nil));
        assert(!boundedText(STR([NSData dataWithBytes:"a\0b" length:3])));
        assert(!validState(nil));
        assert(!validState(decode(DATA(@"{}"))));
        assert(!validState(decode(DATA(@"{bad"))));
        assert(!validState(decode(DATA(@"{\"code\":0,\"time\":1,\"last\":0,\"attempts\":false}"))));
        assert(!validState(decode(DATA(@"{\"code\":0,\"time\":1,\"last\":0,\"attempts\":null}"))));
        assert(!validState(decode(DATA(@"{\"code\":0,\"time\":1,\"last\":0,\"attempts\":\"0\"}"))));
        assert(!validState(decode(DATA(@"{\"code\":0,\"time\":1,\"last\":0,\"attempts\":0.5}"))));
        assert(!validState(decode(DATA(@"{\"code\":23,\"time\":1,\"last\":0,\"attempts\":0}"))));
        assert(validState(decode(DATA(@"{\"code\":20,\"time\":10,\"last\":10,\"attempts\":1}"))));
        assert(validState(decode(DATA(@"{\"code\":48,\"time\":10,\"last\":10,\"attempts\":3}"))));
        puts("State validation tests passed.");
        return 0;
    }
}
