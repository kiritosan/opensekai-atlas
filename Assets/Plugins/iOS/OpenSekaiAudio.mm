#import <AVFoundation/AVFoundation.h>
#import <Foundation/Foundation.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>

namespace {

NSString *DescribePortType(AVAudioSessionPort portType, BOOL *isBluetooth) {
    if ([portType isEqualToString:AVAudioSessionPortBuiltInSpeaker]) return @"speaker";
    if ([portType isEqualToString:AVAudioSessionPortBuiltInReceiver]) return @"earpiece";
    if ([portType isEqualToString:AVAudioSessionPortHeadphones]) return @"wired-headphones";
    if ([portType isEqualToString:AVAudioSessionPortBluetoothA2DP]) {
        if (isBluetooth) *isBluetooth = YES;
        return @"bluetooth-a2dp";
    }
    if ([portType isEqualToString:AVAudioSessionPortBluetoothLE]) {
        if (isBluetooth) *isBluetooth = YES;
        return @"ble-audio";
    }
    if ([portType isEqualToString:AVAudioSessionPortBluetoothHFP]) {
        if (isBluetooth) *isBluetooth = YES;
        return @"bluetooth-hfp";
    }
    if ([portType isEqualToString:AVAudioSessionPortUSBAudio]) return @"usb-audio";
    if ([portType isEqualToString:AVAudioSessionPortHDMI]) return @"hdmi";
    if ([portType isEqualToString:AVAudioSessionPortAirPlay]) return @"airplay";
    if ([portType isEqualToString:AVAudioSessionPortLineOut]) return @"line-out";
    if ([portType isEqualToString:AVAudioSessionPortCarAudio]) return @"car-audio";
    return portType.length > 0 ? portType : @"unknown";
}

} // namespace

extern "C" char *_OpenSekaiAudio_Query(int *outSampleRate, int *outBurstFrames, int *outHasBluetooth) {
    @autoreleasepool {
        AVAudioSession *session = [AVAudioSession sharedInstance];
        double rate = session.sampleRate;
        double bufferDuration = session.IOBufferDuration;

        int sampleRate = rate > 0.0 ? (int)llround(rate) : 0;
        int burstFrames = (rate > 0.0 && bufferDuration > 0.0)
            ? (int)llround(rate * bufferDuration)
            : 0;

        BOOL hasBluetooth = NO;
        NSMutableArray<NSString *> *names = [NSMutableArray array];
        AVAudioSessionRouteDescription *route = session.currentRoute;
        for (AVAudioSessionPortDescription *port in route.outputs) {
            BOOL portBluetooth = NO;
            [names addObject:DescribePortType(port.portType, &portBluetooth)];
            if (portBluetooth) {
                hasBluetooth = YES;
            }
        }

        if (outSampleRate) *outSampleRate = sampleRate;
        if (outBurstFrames) *outBurstFrames = burstFrames;
        if (outHasBluetooth) *outHasBluetooth = hasBluetooth ? 1 : 0;

        NSString *joined = names.count > 0 ? [names componentsJoinedByString:@","] : @"none";
        const char *utf8 = joined.UTF8String ?: "none";
        return strdup(utf8);
    }
}

extern "C" void _OpenSekaiAudio_Free(char *outputs) {
    free(outputs);
}
