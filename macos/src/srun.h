#ifndef SRUN_H
#define SRUN_H
// All strings are UTF-8. No password or request is logged.
int login_fields(const char *user,const char *pass,const char *ip,const char *acid,
                 const char *challenge,char digest[33],char info[8192],char check[41]);
int retry_state(int attempts, long long last, long long now);
#endif
