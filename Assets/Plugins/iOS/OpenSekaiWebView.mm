#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <WebKit/WebKit.h>
#include <stdlib.h>
#include <string.h>

extern "C" UIViewController *UnityGetGLViewController(void);

namespace {

// Status codes matching Android DownloadManager constants expected by ServerChartDownloads.cs.
constexpr NSInteger kDownloadStatusPending = 1;
constexpr NSInteger kDownloadStatusRunning = 2;
constexpr NSInteger kDownloadStatusSuccessful = 8;
constexpr NSInteger kDownloadStatusFailed = 16;

constexpr int64_t kMaxDownloadBytes = 2LL * 1024LL * 1024LL * 1024LL;

NSString *const kDefaultsRecordsKey = @"opensekai.webview.downloads";
NSString *const kDefaultsNextIdKey = @"opensekai.webview.nextDownloadId";
NSString *const kStorageHost = @"tzi998.oss-cn-shanghai.aliyuncs.com";
NSString *const kNextChartPath = @"/next/chart";

NSString *const kNextLabelsScript =
    @"(() => {const u=new URL(location.href);"
     "if(u.origin!=='https://opensekai.com'||u.pathname!=='/next/chart')return null;"
     "const id=u.searchParams.get('id');if(!id)return null;"
     "const z=document.querySelectorAll('.detail-zone'),d=document.querySelectorAll('.detail-difficulty');"
     "if(z.length!==1||d.length!==1||!document.querySelector('a[href=\"/next/preview?id='+CSS.escape(id)+'\"]'))return null;"
     "const zone=['quality','beginner','abstract'].find(x=>z[0].classList.contains(x));"
     "const m=d[0].textContent.match(/·\\s*(\\d+)\\s*$/);"
     "return zone&&m?[id,zone,Number(m[1])]:null})()";

NSString *const kLegacyLabelsScript =
    @"(() => {const u=new URL(location.href);"
     "if(u.origin!=='https://opensekai.com'||u.pathname!=='/chart')return null;"
     "const box=document.querySelector('section.detail .detail-labels');if(!box)return null;"
     "const b=box.querySelector('.zone-badge'), l=box.querySelector('.badge');"
     "const z=['quality','beginner','abstract'].find(x=>b&&b.classList.contains(x));"
     "const m=l&&l.textContent.match(/·\\s*(\\d+)\\s*$/);"
     "return z&&m?[u.searchParams.get('id'),z,Number(m[1])]:null})()";

UIColor *ColorRGB(CGFloat r, CGFloat g, CGFloat b) {
    return [UIColor colorWithRed:r / 255.0 green:g / 255.0 blue:b / 255.0 alpha:1.0];
}

NSSet<NSString *> *ExtraHostsFor(NSString *host) {
    NSMutableSet<NSString *> *extra = [NSMutableSet set];
    NSString *lower = host ? host.lowercaseString : @"";
    if ([lower isEqualToString:@"opensekai.com"] || [lower hasSuffix:@".opensekai.com"]) {
        [extra addObject:kStorageHost];
    }
    return extra;
}

BOOL IsHttpsWithoutUserInfo(NSURL *url) {
    if (!url) return NO;
    NSURLComponents *components = [NSURLComponents componentsWithURL:url resolvingAgainstBaseURL:YES];
    if (!components) return NO;
    if (!components.scheme || ![components.scheme.lowercaseString isEqualToString:@"https"]) return NO;
    if (components.user != nil || components.password != nil) return NO;
    return components.host.length > 0;
}

BOOL IsTrustedURL(NSURL *url, NSSet<NSString *> *hosts) {
    if (!url || hosts.count == 0) return NO;
    NSURLComponents *components = [NSURLComponents componentsWithURL:url resolvingAgainstBaseURL:YES];
    if (!components) return NO;
    if (!components.scheme || ![components.scheme.lowercaseString isEqualToString:@"https"]) return NO;
    if (components.user != nil || components.password != nil) return NO;
    if (components.port != nil && components.port.integerValue != 443) return NO;
    NSString *host = components.host.lowercaseString;
    if (host.length == 0) return NO;
    for (NSString *allowed in hosts) {
        if ([host isEqualToString:allowed] || [host hasSuffix:[@"." stringByAppendingString:allowed]]) {
            return YES;
        }
    }
    return NO;
}

BOOL IsStorageZipURL(NSURL *url) {
    if (!url) return NO;
    NSURLComponents *components = [NSURLComponents componentsWithURL:url resolvingAgainstBaseURL:YES];
    if (!components) return NO;
    if (!components.scheme || ![components.scheme.lowercaseString isEqualToString:@"https"]) return NO;
    if (components.user != nil || components.password != nil) return NO;
    if (components.port != nil && components.port.integerValue != 443) return NO;
    if (!components.host || ![components.host.lowercaseString isEqualToString:kStorageHost]) return NO;
    NSString *path = components.path;
    return path != nil
        && [path hasPrefix:@"/ojskcommunity/"]
        && [path.lowercaseString hasSuffix:@".zip"];
}

NSString *ExtractChartId(NSURL *url) {
    if (!url) return nil;
    NSURLComponents *components = [NSURLComponents componentsWithURL:url resolvingAgainstBaseURL:YES];
    if (!components) return nil;
    if (!components.scheme || ![components.scheme isEqualToString:@"https"]) return nil;
    if (!components.host || ![components.host.lowercaseString isEqualToString:@"opensekai.com"]) return nil;
    if (components.user != nil || components.password != nil) return nil;
    if (components.port != nil && components.port.integerValue != 443) return nil;
    NSString *path = components.path;
    if (!([path isEqualToString:@"/chart"] || [path isEqualToString:@"/download"] || [path isEqualToString:kNextChartPath])) {
        return nil;
    }
    NSMutableArray<NSString *> *ids = [NSMutableArray array];
    for (NSURLQueryItem *item in components.queryItems) {
        if ([item.name isEqualToString:@"id"] && item.value != nil) {
            [ids addObject:item.value];
        }
    }
    if (ids.count != 1) return nil;
    NSString *chartId = ids.firstObject;
    if (chartId.length == 0 || chartId.length > 16) return nil;
    unichar first = [chartId characterAtIndex:0];
    if (first < '1' || first > '9') return nil;
    for (NSUInteger i = 1; i < chartId.length; i++) {
        unichar c = [chartId characterAtIndex:i];
        if (c < '0' || c > '9') return nil;
    }
    return chartId;
}

BOOL IsValidZone(NSString *zone) {
    return [zone isEqualToString:@"quality"]
        || [zone isEqualToString:@"beginner"]
        || [zone isEqualToString:@"abstract"];
}

NSString *DownloadsDirectory(void) {
    NSArray<NSString *> *paths = NSSearchPathForDirectoriesInDomains(NSDocumentDirectory, NSUserDomainMask, YES);
    NSString *documents = paths.firstObject;
    if (documents.length == 0) return nil;
    return [documents stringByAppendingPathComponent:@"Downloads"];
}

BOOL ExcludeFromBackup(NSString *path) {
    if (path.length == 0) return NO;
    NSURL *url = [NSURL fileURLWithPath:path];
    return [url setResourceValue:@YES forKey:NSURLIsExcludedFromBackupKey error:nil];
}

NSString *SanitizeFilename(NSString *suggested) {
    NSString *raw = suggested.length > 0 ? suggested.lastPathComponent : @"chart.zip";
    NSMutableCharacterSet *allowed = [NSMutableCharacterSet alphanumericCharacterSet];
    [allowed addCharactersInString:@"._-"];
    NSMutableString *clean = [NSMutableString stringWithCapacity:raw.length];
    for (NSUInteger i = 0; i < raw.length; i++) {
        unichar c = [raw characterAtIndex:i];
        if ([allowed characterIsMember:c]) {
            [clean appendFormat:@"%C", c];
        } else {
            [clean appendString:@"_"];
        }
    }
    while ([clean hasPrefix:@"."]) {
        [clean deleteCharactersInRange:NSMakeRange(0, 1)];
    }
    if (clean.length == 0) {
        [clean setString:@"chart.zip"];
    }
    if (clean.length > 48) {
        [clean deleteCharactersInRange:NSMakeRange(0, clean.length - 48)];
        while ([clean hasPrefix:@"."]) {
            [clean deleteCharactersInRange:NSMakeRange(0, 1)];
        }
        if (clean.length == 0) {
            [clean setString:@"chart.zip"];
        }
    }
    return clean;
}

UIImage *DrawBarIcon(NSInteger iconIndex, UIColor *color) {
    CGSize size = CGSizeMake(24.0, 24.0);
    UIGraphicsImageRendererFormat *format = [UIGraphicsImageRendererFormat defaultFormat];
    format.opaque = NO;
    UIGraphicsImageRenderer *renderer = [[UIGraphicsImageRenderer alloc] initWithSize:size format:format];
    return [renderer imageWithActions:^(UIGraphicsImageRendererContext *ctx) {
        UIBezierPath *path = [UIBezierPath bezierPath];
        path.lineWidth = 2.1;
        path.lineCapStyle = kCGLineCapRound;
        path.lineJoinStyle = kCGLineJoinRound;
        if (iconIndex == 0) {
            // Back arrow
            [path moveToPoint:CGPointMake(19, 12)];
            [path addLineToPoint:CGPointMake(5, 12)];
            [path moveToPoint:CGPointMake(11, 6)];
            [path addLineToPoint:CGPointMake(5, 12)];
            [path addLineToPoint:CGPointMake(11, 18)];
        } else if (iconIndex == 1) {
            // Refresh arc + arrowhead
            [path addArcWithCenter:CGPointMake(12, 12)
                            radius:8.0
                        startAngle:0.0
                          endAngle:(CGFloat)(312.5 * M_PI / 180.0)
                         clockwise:YES];
            [path moveToPoint:CGPointMake(20, 4)];
            [path addLineToPoint:CGPointMake(20, 9)];
            [path addLineToPoint:CGPointMake(15, 9)];
        } else {
            // Close cross
            [path moveToPoint:CGPointMake(6.5, 6.5)];
            [path addLineToPoint:CGPointMake(17.5, 17.5)];
            [path moveToPoint:CGPointMake(17.5, 6.5)];
            [path addLineToPoint:CGPointMake(6.5, 17.5)];
        }
        [color setStroke];
        [path stroke];
    }];
}

} // namespace

@class OpenSekaiWebViewController;

@interface OpenSekaiActiveDownload : NSObject
@property (nonatomic, copy) NSString *taskId;
@property (nonatomic, strong) WKDownload *download;
@property (nonatomic, strong) WKWebView *retainedWebView;
@property (nonatomic, weak) OpenSekaiWebViewController *controller;
@property (nonatomic, copy) NSString *pageUrl;
@property (nonatomic, copy) NSString *downloadUrl;
@property (nonatomic, copy, nullable) NSString *chartZone;
@property (nonatomic, assign) NSInteger chartLevel;
@property (nonatomic, copy, nullable) NSString *fileName;
@property (nonatomic, assign) BOOL awaitingMetadata;
@property (nonatomic, copy, nullable) void (^pendingDestinationBlock)(BOOL cancelled);
@end

@implementation OpenSekaiActiveDownload
@end

@interface OpenSekaiWebViewController : UIViewController <WKNavigationDelegate, WKUIDelegate>
- (instancetype)initWithURL:(NSURL *)url title:(NSString *)title;
- (void)updateStatusText:(NSString *)text;
@end

@interface OpenSekaiDownloadManager : NSObject <WKDownloadDelegate>
+ (instancetype)sharedManager;
- (OpenSekaiActiveDownload *)registerDownload:(WKDownload *)download
                                      webView:(WKWebView *)webView
                                   controller:(OpenSekaiWebViewController *)controller
                                      pageUrl:(NSString *)pageUrl
                                  downloadUrl:(NSString *)downloadUrl
                                    chartZone:(nullable NSString *)chartZone
                                   chartLevel:(NSInteger)chartLevel
                             awaitingMetadata:(BOOL)awaitingMetadata;
- (void)finishMetadataForTask:(OpenSekaiActiveDownload *)task
                    chartZone:(nullable NSString *)chartZone
                   chartLevel:(NSInteger)chartLevel;
- (BOOL)hasActiveDownloadsForWebView:(WKWebView *)webView;
- (NSString *)queryJson;
- (void)acknowledgeId:(NSString *)taskId;
- (void)cancelId:(NSString *)taskId;
@end

@implementation OpenSekaiDownloadManager {
    NSMutableDictionary<NSString *, OpenSekaiActiveDownload *> *_activeById;
    NSMapTable<WKDownload *, OpenSekaiActiveDownload *> *_activeByDownload;
}

+ (instancetype)sharedManager {
    static OpenSekaiDownloadManager *instance = nil;
    static dispatch_once_t onceToken;
    dispatch_once(&onceToken, ^{
        instance = [[OpenSekaiDownloadManager alloc] init];
    });
    return instance;
}

- (instancetype)init {
    self = [super init];
    if (self) {
        _activeById = [NSMutableDictionary dictionary];
        _activeByDownload = [NSMapTable strongToStrongObjectsMapTable];
        NSString *directory = DownloadsDirectory();
        if (directory.length > 0) {
            NSFileManager *files = [NSFileManager defaultManager];
            ExcludeFromBackup(directory);
            NSMutableSet<NSString *> *recordedNames = [NSMutableSet set];
            for (NSDictionary *saved in [self loadRecordsLocked].allValues) {
                if (![saved isKindOfClass:[NSDictionary class]]) continue;
                NSString *name = saved[@"fileName"];
                if ([name isKindOfClass:[NSString class]]) [recordedNames addObject:name];
            }
            for (NSString *name in [files contentsOfDirectoryAtPath:directory error:nil]) {
                // Old versions could acknowledge a record before removing its generated download.
                if (name.length < 38 || [name characterAtIndex:36] != '_' || [recordedNames containsObject:name]) continue;
                if ([[NSUUID alloc] initWithUUIDString:[name substringToIndex:36]] != nil)
                    [files removeItemAtPath:[directory stringByAppendingPathComponent:name] error:nil];
            }
        }
    }
    return self;
}

- (NSString *)allocateTaskIdLocked {
    NSUserDefaults *defaults = [NSUserDefaults standardUserDefaults];
    int64_t nextId = [defaults integerForKey:kDefaultsNextIdKey];
    if (nextId <= 0) nextId = 1;
    [defaults setInteger:(NSInteger)(nextId + 1) forKey:kDefaultsNextIdKey];
    return [NSString stringWithFormat:@"%lld", nextId];
}

- (NSMutableDictionary<NSString *, NSDictionary *> *)loadRecordsLocked {
    NSDictionary *saved = [[NSUserDefaults standardUserDefaults] dictionaryForKey:kDefaultsRecordsKey];
    return saved ? [saved mutableCopy] : [NSMutableDictionary dictionary];
}

- (void)saveRecordsLocked:(NSDictionary<NSString *, NSDictionary *> *)records {
    NSUserDefaults *defaults = [NSUserDefaults standardUserDefaults];
    [defaults setObject:records forKey:kDefaultsRecordsKey];
    [defaults synchronize];
}

- (void)upsertRecordLockedForTask:(OpenSekaiActiveDownload *)task
                           status:(NSInteger)status
                           reason:(nullable NSString *)reason {
    NSMutableDictionary<NSString *, NSDictionary *> *records = [self loadRecordsLocked];
    NSMutableDictionary *entry = [NSMutableDictionary dictionary];
    entry[@"id"] = task.taskId;
    entry[@"fileName"] = task.fileName ?: @"";
    entry[@"pageUrl"] = task.pageUrl ?: @"";
    entry[@"downloadUrl"] = task.downloadUrl ?: @"";
    entry[@"status"] = @(status);
    if (reason.length > 0) entry[@"reason"] = reason;
    if (task.chartZone.length > 0) {
        entry[@"chartZone"] = task.chartZone;
        entry[@"chartLevel"] = @(task.chartLevel);
    }
    records[task.taskId] = entry;
    [self saveRecordsLocked:records];
}

- (OpenSekaiActiveDownload *)registerDownload:(WKDownload *)download
                                      webView:(WKWebView *)webView
                                   controller:(OpenSekaiWebViewController *)controller
                                      pageUrl:(NSString *)pageUrl
                                  downloadUrl:(NSString *)downloadUrl
                                    chartZone:(nullable NSString *)chartZone
                                   chartLevel:(NSInteger)chartLevel
                             awaitingMetadata:(BOOL)awaitingMetadata {
    OpenSekaiActiveDownload *task = [[OpenSekaiActiveDownload alloc] init];
    @synchronized (self) {
        task.taskId = [self allocateTaskIdLocked];
        task.download = download;
        task.retainedWebView = webView;
        task.controller = controller;
        task.pageUrl = pageUrl ?: @"";
        task.downloadUrl = downloadUrl ?: @"";
        task.chartZone = chartZone;
        task.chartLevel = chartLevel;
        task.awaitingMetadata = awaitingMetadata;
        _activeById[task.taskId] = task;
        [_activeByDownload setObject:task forKey:download];
        [self upsertRecordLockedForTask:task status:kDownloadStatusPending reason:nil];
    }
    download.delegate = self;
    [self checkSizeForTaskId:task.taskId];
    if (awaitingMetadata) {
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 3 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
            [self finishMetadataForTask:task chartZone:nil chartLevel:0];
        });
    }
    return task;
}

- (void)checkSizeForTaskId:(NSString *)taskId {
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)NSEC_PER_SEC), dispatch_get_main_queue(), ^{
        OpenSekaiActiveDownload *task;
        NSString *name;
        @synchronized (self) {
            task = self->_activeById[taskId];
            name = task.fileName;
        }
        if (!task) return;
        NSString *directory = DownloadsDirectory();
        NSString *path = directory.length > 0 && name.length > 0 ? [directory stringByAppendingPathComponent:name] : nil;
        unsigned long long size = path ? [[[NSFileManager defaultManager] attributesOfItemAtPath:path error:nil] fileSize] : 0;
        NSProgress *progress = task.download.progress;
        if (size > (unsigned long long)kMaxDownloadBytes || progress.completedUnitCount > kMaxDownloadBytes ||
            progress.totalUnitCount > kMaxDownloadBytes) {
            [task.download cancel:^(__unused NSData *resumeData) {
                [self failTask:task reason:@"曲包下载超过 2 GiB，已取消。"];
            }];
            return;
        }
        [self checkSizeForTaskId:taskId];
    });
}

- (void)finishMetadataForTask:(OpenSekaiActiveDownload *)task
                    chartZone:(nullable NSString *)chartZone
                   chartLevel:(NSInteger)chartLevel {
    void (^pendingBlock)(BOOL) = nil;
    @synchronized (self) {
        if (!task.awaitingMetadata) return;
        task.awaitingMetadata = NO;
        if (chartZone.length > 0 && chartLevel > 0) {
            task.chartZone = chartZone;
            task.chartLevel = chartLevel;
        }
        if (_activeById[task.taskId] != nil) {
            [self upsertRecordLockedForTask:task status:kDownloadStatusRunning reason:nil];
        }
        pendingBlock = task.pendingDestinationBlock;
        task.pendingDestinationBlock = nil;
    }
    if (pendingBlock) {
        pendingBlock(NO);
    }
}

- (BOOL)hasActiveDownloadsForWebView:(WKWebView *)webView {
    if (!webView) return NO;
    @synchronized (self) {
        for (OpenSekaiActiveDownload *task in _activeById.allValues) {
            if (task.retainedWebView == webView) return YES;
        }
    }
    return NO;
}

- (void)completeDestinationForTask:(OpenSekaiActiveDownload *)task
                          response:(NSURLResponse *)response
                 suggestedFilename:(NSString *)suggestedFilename
                 completionHandler:(void (^)(NSURL * _Nullable destination))completionHandler {
    if (!IsHttpsWithoutUserInfo(response.URL)) {
        [self failTask:task reason:@"仅支持 HTTPS 下载。"];
        completionHandler(nil);
        return;
    }
    if (response.expectedContentLength > kMaxDownloadBytes) {
        [self failTask:task reason:@"曲包下载超过 2 GiB，已取消。"];
        completionHandler(nil);
        return;
    }

    NSString *downloadsDir = DownloadsDirectory();
    if (downloadsDir.length == 0) {
        [self failTask:task reason:@"曲包下载目录不可用。"];
        completionHandler(nil);
        return;
    }
    NSError *dirError = nil;
    if (![[NSFileManager defaultManager] createDirectoryAtPath:downloadsDir
                                   withIntermediateDirectories:YES
                                                    attributes:nil
                                                         error:&dirError] || !ExcludeFromBackup(downloadsDir)) {
        [self failTask:task reason:@"无法创建曲包下载目录。"];
        completionHandler(nil);
        return;
    }

    NSString *cleanName = SanitizeFilename(suggestedFilename);
    NSString *fileName = [NSString stringWithFormat:@"%@_%@", [NSUUID UUID].UUIDString, cleanName];
    NSString *fullPath = [downloadsDir stringByAppendingPathComponent:fileName];
    NSURL *destination = [NSURL fileURLWithPath:fullPath];

    @synchronized (self) {
        if (_activeById[task.taskId] == nil) {
            completionHandler(nil);
            return;
        }
        task.fileName = fileName;
        [self upsertRecordLockedForTask:task status:kDownloadStatusRunning reason:nil];
    }

    completionHandler(destination);
}

- (void)failTask:(OpenSekaiActiveDownload *)task reason:(NSString *)reason {
    NSString *fileName = nil;
    OpenSekaiWebViewController *controller = nil;
    void (^pendingBlock)(BOOL) = nil;
    @synchronized (self) {
        if (_activeById[task.taskId] == nil) return;
        fileName = task.fileName;
        controller = task.controller;
        pendingBlock = task.pendingDestinationBlock;
        task.pendingDestinationBlock = nil;
        task.awaitingMetadata = NO;
        [self upsertRecordLockedForTask:task status:kDownloadStatusFailed reason:reason ?: @"下载失败"];
        [_activeById removeObjectForKey:task.taskId];
        [_activeByDownload removeObjectForKey:task.download];
        task.retainedWebView = nil;
    }
    if (pendingBlock) pendingBlock(YES);
    if (fileName.length > 0) {
        NSString *downloadsDir = DownloadsDirectory();
        if (downloadsDir.length > 0) {
            [[NSFileManager defaultManager] removeItemAtPath:[downloadsDir stringByAppendingPathComponent:fileName] error:nil];
        }
    }
    if (controller) {
        dispatch_async(dispatch_get_main_queue(), ^{
            [controller updateStatusText:(reason.length > 0 ? reason : @"曲包下载失败，请重试")];
        });
    }
}

#pragma mark - WKDownloadDelegate

- (void)download:(WKDownload *)download
    decideDestinationUsingResponse:(NSURLResponse *)response
                 suggestedFilename:(NSString *)suggestedFilename
                 completionHandler:(void (^)(NSURL * _Nullable destination))completionHandler {
    OpenSekaiActiveDownload *task = nil;
    BOOL defer = NO;
    void (^previousBlock)(BOOL) = nil;
    @synchronized (self) {
        task = [_activeByDownload objectForKey:download];
        if (!task) {
            completionHandler(nil);
            return;
        }
        if (task.awaitingMetadata) {
            defer = YES;
            previousBlock = task.pendingDestinationBlock;
            __weak typeof(self) weakSelf = self;
            task.pendingDestinationBlock = ^(BOOL cancelled) {
                if (cancelled || !weakSelf) {
                    completionHandler(nil);
                    return;
                }
                [weakSelf completeDestinationForTask:task
                                            response:response
                                   suggestedFilename:suggestedFilename
                                   completionHandler:completionHandler];
            };
        }
    }
    if (previousBlock) previousBlock(YES);
    if (!defer) {
        [self completeDestinationForTask:task
                                response:response
                       suggestedFilename:suggestedFilename
                       completionHandler:completionHandler];
    }
}

- (void)download:(WKDownload *)download
    willPerformHTTPRedirection:(NSHTTPURLResponse *)response
                    newRequest:(NSURLRequest *)request
               decisionHandler:(void (^)(WKDownloadRedirectPolicy))decisionHandler {
    if (IsHttpsWithoutUserInfo(request.URL)) {
        decisionHandler(WKDownloadRedirectPolicyAllow);
    } else {
        decisionHandler(WKDownloadRedirectPolicyCancel);
    }
}

- (void)downloadDidFinish:(WKDownload *)download {
    OpenSekaiActiveDownload *task = nil;
    OpenSekaiWebViewController *controller = nil;
    @synchronized (self) {
        task = [_activeByDownload objectForKey:download];
        if (!task) return;
        NSString *directory = DownloadsDirectory();
        if (directory.length > 0 && task.fileName.length > 0)
            ExcludeFromBackup([directory stringByAppendingPathComponent:task.fileName]);
        controller = task.controller;
        [self upsertRecordLockedForTask:task status:kDownloadStatusSuccessful reason:nil];
        [_activeById removeObjectForKey:task.taskId];
        [_activeByDownload removeObjectForKey:download];
        task.retainedWebView = nil;
    }
    if (controller) {
        dispatch_async(dispatch_get_main_queue(), ^{
            [controller updateStatusText:@"曲包下载完成，返回游戏自动导入"];
        });
    }
}

- (void)download:(WKDownload *)download
    didFailWithError:(NSError *)error
          resumeData:(nullable NSData *)resumeData {
    OpenSekaiActiveDownload *task = nil;
    @synchronized (self) {
        task = [_activeByDownload objectForKey:download];
    }
    if (!task) return;
    NSString *reason = error.localizedDescription.length > 0 ? error.localizedDescription : @"下载失败";
    [self failTask:task reason:reason];
}

#pragma mark - Query / Acknowledge / Cancel

- (NSString *)queryJson {
    NSString *downloadsDir = DownloadsDirectory();
    NSFileManager *fm = [NSFileManager defaultManager];
    NSMutableArray<NSDictionary *> *result = [NSMutableArray array];

    @synchronized (self) {
        NSDictionary<NSString *, NSDictionary *> *records = [self loadRecordsLocked];
        for (NSString *taskId in records) {
            NSDictionary *saved = records[taskId];
            if (![saved isKindOfClass:[NSDictionary class]]) continue;
            NSMutableDictionary *item = [NSMutableDictionary dictionary];
            item[@"id"] = taskId;
            NSString *fileName = [saved[@"fileName"] isKindOfClass:[NSString class]] ? saved[@"fileName"] : @"";
            NSString *fullPath = (downloadsDir.length > 0 && fileName.length > 0)
                ? [downloadsDir stringByAppendingPathComponent:fileName]
                : @"";
            item[@"path"] = fullPath;
            if ([saved[@"pageUrl"] isKindOfClass:[NSString class]]) item[@"pageUrl"] = saved[@"pageUrl"];
            if ([saved[@"downloadUrl"] isKindOfClass:[NSString class]]) item[@"downloadUrl"] = saved[@"downloadUrl"];
            if ([saved[@"chartZone"] isKindOfClass:[NSString class]]) item[@"chartZone"] = saved[@"chartZone"];
            if ([saved[@"chartLevel"] isKindOfClass:[NSNumber class]]) item[@"chartLevel"] = saved[@"chartLevel"];

            OpenSekaiActiveDownload *active = _activeById[taskId];
            if (active) {
                NSProgress *progress = active.download.progress;
                int64_t completed = progress ? progress.completedUnitCount : 0;
                int64_t total = (progress && progress.totalUnitCount > 0) ? progress.totalUnitCount : -1;
                item[@"status"] = @(completed > 0 ? kDownloadStatusRunning : kDownloadStatusPending);
                item[@"bytes"] = @(completed);
                item[@"total"] = @(total);
            } else {
                NSInteger status = [saved[@"status"] integerValue];
                if (status == kDownloadStatusSuccessful) {
                    if (fullPath.length > 0 && [fm fileExistsAtPath:fullPath]) {
                        NSDictionary *attrs = [fm attributesOfItemAtPath:fullPath error:nil];
                        unsigned long long fileSize = [attrs fileSize];
                        item[@"status"] = @(kDownloadStatusSuccessful);
                        item[@"bytes"] = @(fileSize);
                        item[@"total"] = @(fileSize);
                    } else {
                        item[@"status"] = @(kDownloadStatusFailed);
                        item[@"bytes"] = @(0);
                        item[@"total"] = @(-1);
                        item[@"reason"] = @"下载文件已丢失";
                    }
                } else if (status == kDownloadStatusPending || status == kDownloadStatusRunning) {
                    item[@"status"] = @(kDownloadStatusFailed);
                    item[@"bytes"] = @(0);
                    item[@"total"] = @(-1);
                    item[@"reason"] = @"下载已中断";
                } else {
                    item[@"status"] = @(kDownloadStatusFailed);
                    item[@"bytes"] = @(0);
                    item[@"total"] = @(-1);
                    item[@"reason"] = [saved[@"reason"] isKindOfClass:[NSString class]] ? saved[@"reason"] : @"下载失败";
                }
            }
            [result addObject:item];
        }
    }

    NSError *jsonError = nil;
    NSData *data = [NSJSONSerialization dataWithJSONObject:result options:0 error:&jsonError];
    if (!data || jsonError) return @"[]";
    return [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding] ?: @"[]";
}

- (void)acknowledgeId:(NSString *)taskId {
    if (taskId.length == 0) return;
    @synchronized (self) {
        NSMutableDictionary<NSString *, NSDictionary *> *records = [self loadRecordsLocked];
        [records removeObjectForKey:taskId];
        [self saveRecordsLocked:records];
    }
}

- (void)cancelId:(NSString *)taskId {
    if (taskId.length == 0) return;
    WKDownload *activeDownload = nil;
    NSString *fileName = nil;
    void (^pendingBlock)(BOOL) = nil;
    @synchronized (self) {
        OpenSekaiActiveDownload *task = _activeById[taskId];
        if (task) {
            activeDownload = task.download;
            fileName = task.fileName;
            task.awaitingMetadata = NO;
            pendingBlock = task.pendingDestinationBlock;
            task.pendingDestinationBlock = nil;
            [_activeById removeObjectForKey:taskId];
            [_activeByDownload removeObjectForKey:activeDownload];
            task.retainedWebView = nil;
        }
        NSMutableDictionary<NSString *, NSDictionary *> *records = [self loadRecordsLocked];
        if (fileName.length == 0 && [records[taskId] isKindOfClass:[NSDictionary class]]) {
            fileName = records[taskId][@"fileName"];
        }
        [records removeObjectForKey:taskId];
        [self saveRecordsLocked:records];
    }
    NSString *downloadsDir = DownloadsDirectory();
    NSString *path = downloadsDir.length > 0 && fileName.length > 0 ? [downloadsDir stringByAppendingPathComponent:fileName] : nil;
    if (activeDownload || pendingBlock) {
        dispatch_async(dispatch_get_main_queue(), ^{
            if (pendingBlock) pendingBlock(YES);
            [activeDownload cancel:^(__unused NSData *resumeData) {
                if (path) [[NSFileManager defaultManager] removeItemAtPath:path error:nil];
            }];
        });
    } else if (path) {
        [[NSFileManager defaultManager] removeItemAtPath:path error:nil];
    }
}

@end

@implementation OpenSekaiWebViewController {
    NSURL *_startURL;
    NSString *_initialTitle;
    NSSet<NSString *> *_allowedHosts;
    WKWebView *_webView;
    UILabel *_titleLabel;
    UILabel *_statusLabel;
    UIProgressView *_progressView;
    UILabel *_toastLabel;
    NSString *_rankedChartId;
    NSString *_chartZone;
    NSInteger _chartLevel;
    BOOL _observingProgress;
}

- (instancetype)initWithURL:(NSURL *)url title:(NSString *)title {
    self = [super initWithNibName:nil bundle:nil];
    if (self) {
        _startURL = url;
        _initialTitle = title.length > 0 ? [title copy] : (url.host ?: @"");
        NSMutableSet<NSString *> *hosts = [NSMutableSet set];
        if (url.host.length > 0) {
            [hosts addObject:url.host.lowercaseString];
            [hosts unionSet:ExtraHostsFor(url.host)];
        }
        _allowedHosts = [hosts copy];
        self.modalPresentationStyle = UIModalPresentationFullScreen;
    }
    return self;
}

- (UIStatusBarStyle)preferredStatusBarStyle {
    return UIStatusBarStyleLightContent;
}

- (BOOL)prefersStatusBarHidden {
    return NO;
}

- (void)viewDidLoad {
    [super viewDidLoad];

    UIColor *groundColor = ColorRGB(12, 15, 20);
    UIColor *barColor = ColorRGB(21, 26, 34);
    UIColor *textColor = ColorRGB(242, 244, 247);
    UIColor *mutedColor = ColorRGB(154, 166, 181);
    UIColor *accentColor = ColorRGB(157, 184, 255);

    self.view.backgroundColor = groundColor;

    UIView *barBackdrop = [[UIView alloc] init];
    barBackdrop.backgroundColor = barColor;
    barBackdrop.translatesAutoresizingMaskIntoConstraints = NO;
    [self.view addSubview:barBackdrop];

    UIView *bar = [[UIView alloc] init];
    bar.backgroundColor = barColor;
    bar.translatesAutoresizingMaskIntoConstraints = NO;
    [barBackdrop addSubview:bar];

    UIButton *backButton = [self makeBarButtonWithIcon:0 accessibilityLabel:@"返回" action:@selector(onBackTapped)];
    UIButton *reloadButton = [self makeBarButtonWithIcon:1 accessibilityLabel:@"刷新" action:@selector(onReloadTapped)];
    UIButton *closeButton = [self makeBarButtonWithIcon:2 accessibilityLabel:@"返回游戏" action:@selector(onCloseTapped)];

    _titleLabel = [[UILabel alloc] init];
    _titleLabel.text = _initialTitle;
    _titleLabel.textColor = textColor;
    _titleLabel.font = [UIFont boldSystemFontOfSize:16.0];
    _titleLabel.lineBreakMode = NSLineBreakByTruncatingTail;
    _titleLabel.translatesAutoresizingMaskIntoConstraints = NO;

    _statusLabel = [[UILabel alloc] init];
    _statusLabel.text = @"下载曲包后，返回游戏自动导入";
    _statusLabel.textColor = mutedColor;
    _statusLabel.font = [UIFont systemFontOfSize:12.0];
    _statusLabel.lineBreakMode = NSLineBreakByTruncatingTail;
    _statusLabel.translatesAutoresizingMaskIntoConstraints = NO;

    UIStackView *labels = [[UIStackView alloc] initWithArrangedSubviews:@[_titleLabel, _statusLabel]];
    labels.axis = UILayoutConstraintAxisVertical;
    labels.spacing = 2.0;
    labels.translatesAutoresizingMaskIntoConstraints = NO;

    [bar addSubview:backButton];
    [bar addSubview:labels];
    [bar addSubview:reloadButton];
    [bar addSubview:closeButton];

    _progressView = [[UIProgressView alloc] initWithProgressViewStyle:UIProgressViewStyleBar];
    _progressView.progressTintColor = accentColor;
    _progressView.trackTintColor = barColor;
    _progressView.progress = 0.0f;
    _progressView.hidden = YES;
    _progressView.translatesAutoresizingMaskIntoConstraints = NO;
    [self.view addSubview:_progressView];

    WKWebViewConfiguration *config = [[WKWebViewConfiguration alloc] init];
    config.websiteDataStore = [WKWebsiteDataStore defaultDataStore];
    config.allowsInlineMediaPlayback = YES;

    _webView = [[WKWebView alloc] initWithFrame:CGRectZero configuration:config];
    _webView.opaque = NO;
    _webView.backgroundColor = groundColor;
    _webView.scrollView.backgroundColor = groundColor;
    _webView.allowsBackForwardNavigationGestures = YES;
    _webView.navigationDelegate = self;
    _webView.UIDelegate = self;
    _webView.translatesAutoresizingMaskIntoConstraints = NO;
    [self.view addSubview:_webView];

    [_webView addObserver:self forKeyPath:@"estimatedProgress" options:NSKeyValueObservingOptionNew context:NULL];
    _observingProgress = YES;

    _toastLabel = [[UILabel alloc] init];
    _toastLabel.backgroundColor = [UIColor colorWithRed:21.0/255.0 green:26.0/255.0 blue:34.0/255.0 alpha:0.94];
    _toastLabel.textColor = textColor;
    _toastLabel.font = [UIFont systemFontOfSize:14.0 weight:UIFontWeightMedium];
    _toastLabel.textAlignment = NSTextAlignmentCenter;
    _toastLabel.numberOfLines = 2;
    _toastLabel.layer.cornerRadius = 18.0;
    _toastLabel.layer.masksToBounds = YES;
    _toastLabel.alpha = 0.0;
    _toastLabel.translatesAutoresizingMaskIntoConstraints = NO;
    [self.view addSubview:_toastLabel];

    UILayoutGuide *safe = self.view.safeAreaLayoutGuide;
    [NSLayoutConstraint activateConstraints:@[
        [barBackdrop.topAnchor constraintEqualToAnchor:self.view.topAnchor],
        [barBackdrop.leadingAnchor constraintEqualToAnchor:self.view.leadingAnchor],
        [barBackdrop.trailingAnchor constraintEqualToAnchor:self.view.trailingAnchor],

        [bar.topAnchor constraintEqualToAnchor:safe.topAnchor],
        [bar.leadingAnchor constraintEqualToAnchor:safe.leadingAnchor constant:8.0],
        [bar.trailingAnchor constraintEqualToAnchor:safe.trailingAnchor constant:-8.0],
        [bar.heightAnchor constraintEqualToConstant:56.0],
        [bar.bottomAnchor constraintEqualToAnchor:barBackdrop.bottomAnchor],

        [backButton.leadingAnchor constraintEqualToAnchor:bar.leadingAnchor],
        [backButton.centerYAnchor constraintEqualToAnchor:bar.centerYAnchor],
        [backButton.widthAnchor constraintEqualToConstant:44.0],
        [backButton.heightAnchor constraintEqualToConstant:44.0],

        [closeButton.trailingAnchor constraintEqualToAnchor:bar.trailingAnchor],
        [closeButton.centerYAnchor constraintEqualToAnchor:bar.centerYAnchor],
        [closeButton.widthAnchor constraintEqualToConstant:44.0],
        [closeButton.heightAnchor constraintEqualToConstant:44.0],

        [reloadButton.trailingAnchor constraintEqualToAnchor:closeButton.leadingAnchor constant:-4.0],
        [reloadButton.centerYAnchor constraintEqualToAnchor:bar.centerYAnchor],
        [reloadButton.widthAnchor constraintEqualToConstant:44.0],
        [reloadButton.heightAnchor constraintEqualToConstant:44.0],

        [labels.leadingAnchor constraintEqualToAnchor:backButton.trailingAnchor constant:8.0],
        [labels.trailingAnchor constraintEqualToAnchor:reloadButton.leadingAnchor constant:-8.0],
        [labels.centerYAnchor constraintEqualToAnchor:bar.centerYAnchor],

        [_progressView.topAnchor constraintEqualToAnchor:barBackdrop.bottomAnchor],
        [_progressView.leadingAnchor constraintEqualToAnchor:self.view.leadingAnchor],
        [_progressView.trailingAnchor constraintEqualToAnchor:self.view.trailingAnchor],
        [_progressView.heightAnchor constraintEqualToConstant:3.0],

        [_webView.topAnchor constraintEqualToAnchor:_progressView.bottomAnchor],
        [_webView.leadingAnchor constraintEqualToAnchor:self.view.leadingAnchor],
        [_webView.trailingAnchor constraintEqualToAnchor:self.view.trailingAnchor],
        [_webView.bottomAnchor constraintEqualToAnchor:self.view.bottomAnchor],

        [_toastLabel.centerXAnchor constraintEqualToAnchor:self.view.centerXAnchor],
        [_toastLabel.bottomAnchor constraintEqualToAnchor:safe.bottomAnchor constant:-20.0],
        [_toastLabel.widthAnchor constraintLessThanOrEqualToAnchor:safe.widthAnchor constant:-32.0],
        [_toastLabel.heightAnchor constraintGreaterThanOrEqualToConstant:36.0],
    ]];

    [_webView loadRequest:[NSURLRequest requestWithURL:_startURL]];
}

- (UIButton *)makeBarButtonWithIcon:(NSInteger)iconIndex
                 accessibilityLabel:(NSString *)label
                             action:(SEL)action {
    UIButton *button = [UIButton buttonWithType:UIButtonTypeSystem];
    UIImage *icon = [DrawBarIcon(iconIndex, ColorRGB(242, 244, 247)) imageWithRenderingMode:UIImageRenderingModeAlwaysOriginal];
    [button setImage:icon forState:UIControlStateNormal];
    button.backgroundColor = [UIColor colorWithWhite:1.0 alpha:0.06];
    button.layer.cornerRadius = 22.0;
    button.accessibilityLabel = label;
    button.translatesAutoresizingMaskIntoConstraints = NO;
    [button addTarget:self action:action forControlEvents:UIControlEventTouchUpInside];
    return button;
}

- (void)updateStatusText:(NSString *)text {
    if (text.length > 0) {
        _statusLabel.text = text;
    }
}

- (void)showToast:(NSString *)message {
    _toastLabel.text = [NSString stringWithFormat:@"  %@  ", message];
    [UIView animateWithDuration:0.2 animations:^{
        self->_toastLabel.alpha = 1.0;
    }];
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(2.6 * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{
        [UIView animateWithDuration:0.35 animations:^{
            self->_toastLabel.alpha = 0.0;
        }];
    });
}

- (void)onBackTapped {
    if (_webView.canGoBack) {
        [_webView goBack];
    } else {
        [self closeBrowser];
    }
}

- (void)onReloadTapped {
    [_webView reload];
}

- (void)onCloseTapped {
    [self closeBrowser];
}

- (void)closeBrowser {
    [self detachWebView];
    [self dismissViewControllerAnimated:YES completion:nil];
}

- (void)detachWebView {
    if (!_webView) return;
    if (_observingProgress) {
        [_webView removeObserver:self forKeyPath:@"estimatedProgress"];
        _observingProgress = NO;
    }
    _webView.navigationDelegate = nil;
    _webView.UIDelegate = nil;
    [_webView stopLoading];
    [_webView removeFromSuperview];
    // If a WKDownload is still active, OpenSekaiDownloadManager retains _webView until it finishes.
    if (![[OpenSekaiDownloadManager sharedManager] hasActiveDownloadsForWebView:_webView]) {
        [_webView loadHTMLString:@"" baseURL:nil];
    }
    _webView = nil;
}

- (void)dealloc {
    if (_webView && _observingProgress) {
        [_webView removeObserver:self forKeyPath:@"estimatedProgress"];
        _observingProgress = NO;
    }
}

- (void)observeValueForKeyPath:(NSString *)keyPath
                      ofObject:(id)object
                        change:(NSDictionary<NSKeyValueChangeKey, id> *)change
                       context:(void *)context {
    if (object == _webView && [keyPath isEqualToString:@"estimatedProgress"]) {
        float value = (float)_webView.estimatedProgress;
        _progressView.progress = value;
        _progressView.hidden = value >= 1.0f;
        return;
    }
    [super observeValueForKeyPath:keyPath ofObject:object change:change context:context];
}

#pragma mark - Security & Ranked Chart Metadata

- (BOOL)canStartDownloadToURL:(NSURL *)targetURL fromPageURL:(NSURL *)pageURL {
    return IsHttpsWithoutUserInfo(targetURL) && IsTrustedURL(pageURL, _allowedHosts);
}

- (void)captureLegacyChartIfNeeded:(WKWebView *)webView pageURL:(NSURL *)pageURL {
    NSString *chartId = ExtractChartId(pageURL);
    if (!chartId || ![pageURL.path isEqualToString:@"/chart"]) return;
    _rankedChartId = nil;
    __weak typeof(self) weakSelf = self;
    [webView evaluateJavaScript:kLegacyLabelsScript completionHandler:^(id result, NSError *error) {
        OpenSekaiWebViewController *strongSelf = weakSelf;
        if (!strongSelf || error || ![result isKindOfClass:[NSArray class]]) return;
        NSArray *values = (NSArray *)result;
        if (values.count != 3) return;
        NSString *returnedId = [values[0] isKindOfClass:[NSString class]] ? values[0] : nil;
        NSString *zone = [values[1] isKindOfClass:[NSString class]] ? values[1] : nil;
        NSInteger level = [values[2] isKindOfClass:[NSNumber class]] ? [values[2] integerValue] : 0;
        if (![chartId isEqualToString:returnedId] || !IsValidZone(zone) || level <= 0) return;
        strongSelf->_rankedChartId = chartId;
        strongSelf->_chartZone = zone;
        strongSelf->_chartLevel = level;
    }];
}

- (void)handleDownload:(WKDownload *)download
           fromWebView:(WKWebView *)webView
           downloadURL:(NSURL *)downloadURL {
    NSURL *pageURL = webView.URL;
    NSString *pageString = pageURL.absoluteString ?: @"";
    NSString *downloadString = downloadURL.absoluteString ?: (download.originalRequest.URL.absoluteString ?: @"");
    NSString *chartId = ExtractChartId(pageURL);

    if (chartId != nil && [pageURL.path isEqualToString:kNextChartPath]) {
        OpenSekaiActiveDownload *task = [[OpenSekaiDownloadManager sharedManager]
            registerDownload:download
                     webView:webView
                  controller:self
                     pageUrl:pageString
                 downloadUrl:downloadString
                   chartZone:nil
                  chartLevel:0
            awaitingMetadata:YES];

        BOOL isStorage = IsStorageZipURL(downloadURL ?: download.originalRequest.URL);
        [webView evaluateJavaScript:kNextLabelsScript completionHandler:^(id result, NSError *error) {
            NSString *zone = nil;
            NSInteger level = 0;
            if (isStorage && !error && [result isKindOfClass:[NSArray class]]) {
                NSArray *values = (NSArray *)result;
                if (values.count == 3) {
                    NSString *returnedId = [values[0] isKindOfClass:[NSString class]] ? values[0] : nil;
                    NSString *candidateZone = [values[1] isKindOfClass:[NSString class]] ? values[1] : nil;
                    NSInteger candidateLevel = [values[2] isKindOfClass:[NSNumber class]] ? [values[2] integerValue] : 0;
                    if ([chartId isEqualToString:returnedId] && IsValidZone(candidateZone) && candidateLevel > 0) {
                        zone = candidateZone;
                        level = candidateLevel;
                    }
                }
            }
            [[OpenSekaiDownloadManager sharedManager] finishMetadataForTask:task chartZone:zone chartLevel:level];
        }];
    } else {
        NSURL *fileURL = downloadURL ?: download.originalRequest.URL;
        NSURLComponents *fileComp = fileURL ? [NSURLComponents componentsWithURL:fileURL resolvingAgainstBaseURL:YES] : nil;
        BOOL publisherFile = fileComp != nil
            && [fileComp.scheme.lowercaseString isEqualToString:@"https"]
            && fileComp.user == nil && fileComp.password == nil
            && (fileComp.port == nil || fileComp.port.integerValue == 443)
            && ([fileComp.host.lowercaseString isEqualToString:kStorageHost]
                || (chartId != nil && [chartId isEqualToString:ExtractChartId(fileURL)] && [fileComp.path isEqualToString:@"/download"]));
        BOOL matched = chartId != nil
            && [chartId isEqualToString:_rankedChartId]
            && publisherFile
            && ([pageURL.path isEqualToString:@"/download"] || [chartId isEqualToString:ExtractChartId(fileURL)]);

        [[OpenSekaiDownloadManager sharedManager]
            registerDownload:download
                     webView:webView
                  controller:self
                     pageUrl:pageString
                 downloadUrl:downloadString
                   chartZone:(matched ? _chartZone : nil)
                  chartLevel:(matched ? _chartLevel : 0)
            awaitingMetadata:NO];
    }

    [self updateStatusText:@"曲包下载中，完成后自动导入"];
    [self showToast:@"曲包下载已开始，可继续浏览谱面或返回游戏"];
}

#pragma mark - WKNavigationDelegate

- (void)webView:(WKWebView *)webView
    decidePolicyForNavigationAction:(WKNavigationAction *)navigationAction
                    decisionHandler:(void (^)(WKNavigationActionPolicy))decisionHandler {
    NSURL *targetURL = navigationAction.request.URL;

    if (navigationAction.shouldPerformDownload) {
        if ([self canStartDownloadToURL:targetURL fromPageURL:webView.URL]) {
            decisionHandler(WKNavigationActionPolicyDownload);
        } else {
            [self updateStatusText:@"仅支持本站页面发起的 HTTPS 下载；不支持 blob/data 链接。"];
            decisionHandler(WKNavigationActionPolicyCancel);
        }
        return;
    }

    if (navigationAction.targetFrame != nil && !navigationAction.targetFrame.isMainFrame) {
        NSString *scheme = targetURL.scheme.lowercaseString;
        BOOL allowSubframe = [scheme isEqualToString:@"https"] || [scheme isEqualToString:@"about"];
        decisionHandler(allowSubframe ? WKNavigationActionPolicyAllow : WKNavigationActionPolicyCancel);
        return;
    }

    if (IsTrustedURL(targetURL, _allowedHosts)) {
        if (navigationAction.targetFrame == nil) {
            [webView loadRequest:navigationAction.request];
            decisionHandler(WKNavigationActionPolicyCancel);
        } else {
            decisionHandler(WKNavigationActionPolicyAllow);
        }
        return;
    }

    [self updateStatusText:[NSString stringWithFormat:@"已拦截站外链接：仅允许 %@ 的 HTTPS 网页", _titleLabel.text]];
    decisionHandler(WKNavigationActionPolicyCancel);
}

- (void)webView:(WKWebView *)webView
    decidePolicyForNavigationResponse:(WKNavigationResponse *)navigationResponse
                      decisionHandler:(void (^)(WKNavigationResponsePolicy))decisionHandler {
    NSURLResponse *response = navigationResponse.response;
    BOOL isAttachment = NO;
    if ([response isKindOfClass:[NSHTTPURLResponse class]]) {
        NSHTTPURLResponse *http = (NSHTTPURLResponse *)response;
        NSString *disposition = [http valueForHTTPHeaderField:@"Content-Disposition"];
        if (disposition && [disposition.lowercaseString containsString:@"attachment"]) {
            isAttachment = YES;
        }
    }

    NSString *mime = response.MIMEType.lowercaseString ?: @"";
    BOOL isBinaryArchiveMime = [mime isEqualToString:@"application/zip"]
        || [mime isEqualToString:@"application/x-zip-compressed"]
        || [mime isEqualToString:@"application/octet-stream"];
    BOOL shouldDownload = isAttachment
        || (navigationResponse.isForMainFrame && !navigationResponse.canShowMIMEType)
        || (!navigationResponse.isForMainFrame && !navigationResponse.canShowMIMEType && isBinaryArchiveMime);

    if (shouldDownload) {
        if ([self canStartDownloadToURL:response.URL fromPageURL:webView.URL]) {
            decisionHandler(WKNavigationResponsePolicyDownload);
        } else {
            [self updateStatusText:@"仅支持本站页面发起的 HTTPS 下载；不支持 blob/data 链接。"];
            decisionHandler(WKNavigationResponsePolicyCancel);
        }
        return;
    }

    if (navigationResponse.isForMainFrame) {
        if (IsTrustedURL(response.URL, _allowedHosts)) {
            decisionHandler(WKNavigationResponsePolicyAllow);
        } else {
            [self updateStatusText:[NSString stringWithFormat:@"已拦截站外链接：仅允许 %@ 的 HTTPS 网页", _titleLabel.text]];
            decisionHandler(WKNavigationResponsePolicyCancel);
        }
        return;
    }

    NSString *scheme = response.URL.scheme.lowercaseString;
    BOOL allowSubframe = [scheme isEqualToString:@"https"] || [scheme isEqualToString:@"about"];
    decisionHandler(allowSubframe ? WKNavigationResponsePolicyAllow : WKNavigationResponsePolicyCancel);
}

- (void)webView:(WKWebView *)webView
    navigationAction:(WKNavigationAction *)navigationAction
    didBecomeDownload:(WKDownload *)download {
    [self handleDownload:download fromWebView:webView downloadURL:navigationAction.request.URL];
}

- (void)webView:(WKWebView *)webView
    navigationResponse:(WKNavigationResponse *)navigationResponse
     didBecomeDownload:(WKDownload *)download {
    [self handleDownload:download fromWebView:webView downloadURL:navigationResponse.response.URL];
}

- (void)webView:(WKWebView *)webView didFinishNavigation:(WKNavigation *)navigation {
    _progressView.hidden = YES;
    [self captureLegacyChartIfNeeded:webView pageURL:webView.URL];
}

- (void)webView:(WKWebView *)webView
    didFailProvisionalNavigation:(WKNavigation *)navigation
                       withError:(NSError *)error {
    // Ignore cancellations triggered by turning a navigation into WKDownload (WebKitErrorFrameLoadInterruptedByPolicyChange = 102).
    if (error.code == NSURLErrorCancelled || ([error.domain isEqualToString:@"WebKitErrorDomain"] && error.code == 102)) {
        return;
    }
    _progressView.hidden = YES;
    [self updateStatusText:@"网页加载失败，请检查网络后点刷新"];
}

- (void)webView:(WKWebView *)webView
    didFailNavigation:(WKNavigation *)navigation
            withError:(NSError *)error {
    if (error.code == NSURLErrorCancelled || ([error.domain isEqualToString:@"WebKitErrorDomain"] && error.code == 102)) {
        return;
    }
    _progressView.hidden = YES;
    [self updateStatusText:@"网页加载失败，请检查网络后点刷新"];
}

#pragma mark - WKUIDelegate

- (nullable WKWebView *)webView:(WKWebView *)webView
 createWebViewWithConfiguration:(WKWebViewConfiguration *)configuration
            forNavigationAction:(WKNavigationAction *)navigationAction
                 windowFeatures:(WKWindowFeatures *)windowFeatures {
    if (navigationAction.targetFrame == nil && IsTrustedURL(navigationAction.request.URL, _allowedHosts)) {
        [webView loadRequest:navigationAction.request];
    }
    return nil;
}

- (void)webView:(WKWebView *)webView
    runJavaScriptAlertPanelWithMessage:(NSString *)message
                      initiatedByFrame:(WKFrameInfo *)frame
                     completionHandler:(void (^)(void))completionHandler {
    if (self.viewIfLoaded.window == nil || self.isBeingDismissed) {
        completionHandler();
        return;
    }
    UIAlertController *alert = [UIAlertController alertControllerWithTitle:_titleLabel.text
                                                                   message:message
                                                            preferredStyle:UIAlertControllerStyleAlert];
    [alert addAction:[UIAlertAction actionWithTitle:@"确定" style:UIAlertActionStyleDefault handler:^(UIAlertAction *a) {
        completionHandler();
    }]];
    [self presentViewController:alert animated:YES completion:nil];
}

- (void)webView:(WKWebView *)webView
    runJavaScriptConfirmPanelWithMessage:(NSString *)message
                        initiatedByFrame:(WKFrameInfo *)frame
                       completionHandler:(void (^)(BOOL result))completionHandler {
    if (self.viewIfLoaded.window == nil || self.isBeingDismissed) {
        completionHandler(NO);
        return;
    }
    UIAlertController *alert = [UIAlertController alertControllerWithTitle:_titleLabel.text
                                                                   message:message
                                                            preferredStyle:UIAlertControllerStyleAlert];
    [alert addAction:[UIAlertAction actionWithTitle:@"取消" style:UIAlertActionStyleCancel handler:^(UIAlertAction *a) {
        completionHandler(NO);
    }]];
    [alert addAction:[UIAlertAction actionWithTitle:@"确定" style:UIAlertActionStyleDefault handler:^(UIAlertAction *a) {
        completionHandler(YES);
    }]];
    [self presentViewController:alert animated:YES completion:nil];
}

@end

static UIViewController *TopMostViewController(void) {
    UIViewController *root = UnityGetGLViewController();
    while (root.presentedViewController != nil && !root.presentedViewController.isBeingDismissed) {
        root = root.presentedViewController;
    }
    return root;
}

extern "C" void _OpenSekaiWebView_Open(const char *url, const char *title) {
    NSString *urlString = url ? [NSString stringWithUTF8String:url] : @"";
    NSString *titleString = title ? [NSString stringWithUTF8String:title] : @"";
    NSURL *parsed = [NSURL URLWithString:urlString];
    if (!IsHttpsWithoutUserInfo(parsed)) return;

    dispatch_async(dispatch_get_main_queue(), ^{
        UIViewController *presenter = TopMostViewController();
        if (!presenter) return;
        OpenSekaiWebViewController *browser = [[OpenSekaiWebViewController alloc] initWithURL:parsed title:titleString];
        [presenter presentViewController:browser animated:YES completion:nil];
    });
}

extern "C" char *_OpenSekaiWebView_Query(void) {
    NSString *json = [[OpenSekaiDownloadManager sharedManager] queryJson];
    const char *utf8 = json.UTF8String ?: "[]";
    return strdup(utf8);
}

extern "C" void _OpenSekaiWebView_Free(char *json) {
    free(json);
}

extern "C" void _OpenSekaiWebView_Acknowledge(const char *taskId) {
    if (!taskId) return;
    NSString *idString = [NSString stringWithUTF8String:taskId];
    [[OpenSekaiDownloadManager sharedManager] acknowledgeId:idString];
}

extern "C" void _OpenSekaiWebView_Cancel(const char *taskId) {
    if (!taskId) return;
    NSString *idString = [NSString stringWithUTF8String:taskId];
    [[OpenSekaiDownloadManager sharedManager] cancelId:idString];
}
