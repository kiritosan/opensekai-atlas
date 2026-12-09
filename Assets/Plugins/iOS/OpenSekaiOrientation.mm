#import <UIKit/UIKit.h>

extern "C" UIViewController *UnityGetGLViewController(void);

extern "C" int _OpenSekai_CurrentLandscapeSide(void) {
    UIWindowScene *scene = UnityGetGLViewController().view.window.windowScene;
    // UIKit names interface orientations opposite the corresponding device orientations.
    if (scene.interfaceOrientation == UIInterfaceOrientationLandscapeRight) return 1;
    if (scene.interfaceOrientation == UIInterfaceOrientationLandscapeLeft) return 2;
    return 0;
}
